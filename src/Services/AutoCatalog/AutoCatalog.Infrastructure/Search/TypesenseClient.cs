using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using AutoCatalog.Application.Abstractions.Search;
using AutoCatalog.Application.Cars.SearchCars;
using BuildingBlocks.Application.Paging;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Logging;

namespace AutoCatalog.Infrastructure.Search;

internal sealed class TypesenseClient(HttpClient client, ILogger<TypesenseClient> logger) : ICarSearch
{
    internal const string ApiKeyHeader = "X-TYPESENSE-API-KEY";
    internal const string Alias = "cars";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<SearchCarsResponse?> SearchAsync(string query, PageParameters page, CancellationToken cancellationToken)
    {
        var path = QueryHelpers.AddQueryString($"collections/{Alias}/documents/search", new Dictionary<string, string?>
        {
            ["q"] = query,
            ["query_by"] = "searchText",
            ["prefix"] = "true",
            ["num_typos"] = "1",
            ["max_candidates"] = "10000",
            ["drop_tokens_threshold"] = "0",
            ["sort_by"] = "_text_match:desc,sortId:asc",
            ["page"] = page.PageNumber.ToString(CultureInfo.InvariantCulture),
            ["per_page"] = page.PageSize.ToString(CultureInfo.InvariantCulture),
            ["include_fields"] = "car",
        });

        try
        {
            using var response = await SendAsync(HttpMethod.Get, path, null, cancellationToken);
            if (response.StatusCode == HttpStatusCode.NotFound)
                return null;

            response.EnsureSuccessStatusCode();
            var result = await ReadJsonAsync<SearchResponse>(response, cancellationToken);
            var cars = result.Hits.Select(hit => hit.Document.Car).ToArray();
            return new SearchCarsResponse(cars, result.Found, page.PageNumber, page.PageSize);
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or IOException ||
                                          exception is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            logger.LogDebug(exception, "Catalog search could not query Typesense");
            return null;
        }
    }

    internal static string ComputeSnapshotHash(IEnumerable<CarSearchDocument> documents)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData("cars-v1\n"u8);
        foreach (var document in documents)
        {
            hash.AppendData(JsonSerializer.SerializeToUtf8Bytes(document, JsonOptions));
            hash.AppendData("\n"u8);
        }

        return Convert.ToHexString(hash.GetHashAndReset());
    }

    internal async Task<string?> GetAliasTargetAsync(CancellationToken cancellationToken)
    {
        using var response = await SendAsync(HttpMethod.Get, $"aliases/{Alias}", null, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return null;

        response.EnsureSuccessStatusCode();
        return (await ReadJsonAsync<AliasTarget>(response, cancellationToken)).CollectionName;
    }

    internal async Task<bool> IsPublishedSnapshotAsync(
        string collection,
        string snapshotHash,
        int documentCount,
        CancellationToken cancellationToken)
    {
        using var response = await SendAsync(HttpMethod.Get, $"collections/{collection}", null, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
            return false;

        response.EnsureSuccessStatusCode();
        var collectionInfo = await ReadJsonAsync<CollectionInfo>(response, cancellationToken);
        return collectionInfo.Metadata?.SnapshotHash == snapshotHash && collectionInfo.DocumentCount == documentCount;
    }

    internal async Task RecreateCollectionAsync(string collection, string snapshotHash, CancellationToken cancellationToken)
    {
        using var deleted = await SendAsync(HttpMethod.Delete, $"collections/{collection}?compact_store=true", null, cancellationToken);
        if (deleted.StatusCode != HttpStatusCode.NotFound)
            deleted.EnsureSuccessStatusCode();

        var schema = new
        {
            name = collection,
            fields = new[]
            {
                new { name = "searchText", type = "string", sort = false },
                new { name = "sortId", type = "string", sort = true },
            },
            metadata = new CollectionMetadata(snapshotHash),
        };

        using var created = await SendAsync(HttpMethod.Post, "collections", JsonContent.Create(schema, options: JsonOptions), cancellationToken);
        created.EnsureSuccessStatusCode();
    }

    internal async Task ImportAsync(string collection, CarSearchDocument[] documents, CancellationToken cancellationToken)
    {
        var payload = new StringBuilder();
        foreach (var document in documents)
            payload.Append(JsonSerializer.Serialize(document, JsonOptions)).Append('\n');

        using var response = await SendAsync(
            HttpMethod.Post,
            $"collections/{collection}/documents/import?action=create&dirty_values=reject",
            new StringContent(payload.ToString(), Encoding.UTF8, "text/plain"),
            cancellationToken);
        response.EnsureSuccessStatusCode();

        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(cancellationToken));
        foreach (var document in documents)
        {
            var line = await reader.ReadLineAsync(cancellationToken);
            if (line is null)
                throw new InvalidDataException($"Typesense returned no import result for car configuration {document.Id}.");

            var result = JsonSerializer.Deserialize<ImportResult>(line, JsonOptions);
            if (result?.Success != true)
                throw new InvalidDataException($"Typesense rejected car configuration {document.Id}: {result?.Error}");
        }

        if (await reader.ReadLineAsync(cancellationToken) is not null)
            throw new InvalidDataException("Typesense returned more import results than documents sent.");
    }

    internal async Task PublishAsync(string collection, CancellationToken cancellationToken)
    {
        using var response = await SendAsync(
            HttpMethod.Put,
            $"aliases/{Alias}",
            JsonContent.Create(new AliasTarget(collection), options: JsonOptions),
            cancellationToken);
        response.EnsureSuccessStatusCode();
    }

    private async Task<HttpResponseMessage> SendAsync(
        HttpMethod method,
        string path,
        HttpContent? content,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(method, path) { Content = content };
        if (client.BaseAddress is null || !client.DefaultRequestHeaders.Contains(ApiKeyHeader))
            throw new HttpRequestException("Typesense endpoint and API key must be configured.");

        return await client.SendAsync(request, cancellationToken);
    }

    private static async Task<T> ReadJsonAsync<T>(HttpResponseMessage response, CancellationToken cancellationToken)
        where T : class => await response.Content.ReadFromJsonAsync<T>(JsonOptions, cancellationToken)
            ?? throw new JsonException("Typesense returned an empty JSON response.");

    private sealed record SearchResponse([property: JsonRequired] int Found, [property: JsonRequired] SearchHit[] Hits);

    private sealed record SearchHit([property: JsonRequired] CarSearchDocument Document);

    private sealed record AliasTarget([property: JsonPropertyName("collection_name"), JsonRequired] string CollectionName);

    private sealed record CollectionInfo([property: JsonPropertyName("num_documents")] int DocumentCount, CollectionMetadata? Metadata);

    private sealed record CollectionMetadata(string SnapshotHash);

    private sealed record ImportResult([property: JsonRequired] bool Success, string? Error);
}
