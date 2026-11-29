using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Yarp.ReverseProxy.Configuration;

namespace ApiGateway;

internal sealed class GatewayUpstreams(HttpClient client, IProxyConfigProvider proxyConfiguration)
{
    internal static IReadOnlyDictionary<string, string> Services { get; } = new Dictionary<string, string>
    {
        ["ad-service"] = "Ad Service",
        ["auto-catalog"] = "Auto Catalog",
        ["profile-service"] = "Profile Service",
    };

    internal Task<JsonObject?> GetOpenApiAsync(string service, CancellationToken cancellationToken) =>
        client.GetFromJsonAsync<JsonObject>(GetAddress(service, "/swagger/v1/swagger.json"), cancellationToken);

    internal async Task<KeyValuePair<string, string>> GetHealthAsync(
        string service,
        CancellationToken cancellationToken)
    {
        string status;
        try
        {
            using var response = await client.GetAsync(GetAddress(service, "/health"), cancellationToken);
            if (response.StatusCode == HttpStatusCode.OK)
            {
                var health = await response.Content.ReadFromJsonAsync<JsonObject>(cancellationToken);
                status = health?["status"] is JsonValue value && value.TryGetValue<string>(out var reportedStatus) &&
                    string.Equals(reportedStatus, "Healthy", StringComparison.OrdinalIgnoreCase)
                    ? "healthy"
                    : "unhealthy";
            }
            else
            {
                status = "unhealthy";
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            status = "timeout";
        }
        catch (HttpRequestException)
        {
            status = "unreachable";
        }
        catch (JsonException)
        {
            status = "unhealthy";
        }

        return new KeyValuePair<string, string>(service, status);
    }

    private Uri GetAddress(string service, string path)
    {
        var cluster = proxyConfiguration.GetConfig().Clusters.Single(cluster => cluster.ClusterId == service);
        var destination = cluster.Destinations!.Values.Single();
        return new Uri(new Uri(destination.Address), path);
    }
}
