using System.Text.Json;
using System.Text.Json.Nodes;

namespace ApiGateway;

internal static class GatewayEndpoints
{
    internal static async Task<IResult> GetHealthAsync(GatewayUpstreams upstreams, CancellationToken cancellationToken)
    {
        var results = await Task.WhenAll(GatewayUpstreams.Services.Keys.Select(
            service => upstreams.GetHealthAsync(service, cancellationToken)));
        var healthy = results.All(result => result.Value == "healthy");

        return Results.Json(
            new { status = healthy ? "healthy" : "unhealthy", services = results.ToDictionary() },
            statusCode: healthy ? StatusCodes.Status200OK : StatusCodes.Status503ServiceUnavailable);
    }

    internal static async Task<IResult> GetOpenApiAsync(
        string service,
        GatewayUpstreams upstreams,
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        if (!GatewayUpstreams.Services.ContainsKey(service))
        {
            return Results.NotFound();
        }

        try
        {
            var document = await upstreams.GetOpenApiAsync(service, cancellationToken);
            if (document?["components"]?["securitySchemes"]?["Keycloak"]?["flows"]?["authorizationCode"]
                is not JsonObject authorizationCode)
            {
                return Results.StatusCode(StatusCodes.Status502BadGateway);
            }

            var realm = configuration["Keycloak:RealmUrl"]!.TrimEnd('/');
            authorizationCode["authorizationUrl"] = $"{realm}/protocol/openid-connect/auth";
            authorizationCode["tokenUrl"] = $"{realm}/protocol/openid-connect/token";
            document["servers"] = new JsonArray(new JsonObject { ["url"] = "/api" });

            return Results.Json(document);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Results.StatusCode(StatusCodes.Status504GatewayTimeout);
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException)
        {
            return Results.StatusCode(StatusCodes.Status502BadGateway);
        }
    }
}
