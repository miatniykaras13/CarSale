using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Xunit;

namespace ApiGateway.Tests;

public sealed class GatewayTests : IAsyncLifetime
{
    private static readonly string[] Services = ["ad-service", "auto-catalog", "profile-service"];
    private readonly Dictionary<string, WebApplication> upstreams = new();
    private WebApplicationFactory<Program> factory = null!;
    private HttpClient client = null!;
    private string? unhealthyService;
    private string? slowService;

    public async Task InitializeAsync()
    {
        var configuration = new Dictionary<string, string?>();
        foreach (var service in Services)
        {
            var upstream = await StartUpstreamAsync(service);
            upstreams.Add(service, upstream);
            configuration[$"ReverseProxy:Clusters:{service}:Destinations:primary:Address"] = upstream.Urls.Single();
        }

        factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder
            .UseEnvironment("Production")
            .ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(configuration)));
        client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
    }

    public async Task DisposeAsync()
    {
        client?.Dispose();
        if (factory is not null)
        {
            await factory.DisposeAsync();
        }

        foreach (var upstream in upstreams.Values)
        {
            await upstream.DisposeAsync();
        }
    }

    [Theory]
    [InlineData("/api/ads?include=images", "/ads", "ad-service")]
    [InlineData("/api/brands/42", "/brands/42", "auto-catalog")]
    [InlineData("/api/profiles/me", "/profiles/me", "profile-service")]
    public async Task RoutesPublicRequests(string path, string upstreamPath, string service)
    {
        using var response = await client.GetAsync(path);
        var forwarded = await ReadJsonAsync(response);

        Assert.Equal(service, (string?)forwarded["service"]);
        Assert.Equal(upstreamPath, (string?)forwarded["path"]);
        Assert.Equal(new Uri(client.BaseAddress!, path).Query, (string?)forwarded["query"]);
    }

    [Fact]
    public async Task ForwardsCarUpdateWithBearerTokenAndBody()
    {
        var carId = Guid.NewGuid();
        const string body = """{"year":2004}""";
        using var request = new HttpRequestMessage(HttpMethod.Put, $"/api/cars/{carId}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "test-token");
        request.Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");

        using var response = await client.SendAsync(request);
        var forwarded = await ReadJsonAsync(response);

        Assert.Equal("auto-catalog", (string?)forwarded["service"]);
        Assert.Equal("PUT", (string?)forwarded["method"]);
        Assert.Equal($"/cars/{carId}", (string?)forwarded["path"]);
        Assert.Equal("Bearer test-token", (string?)forwarded["authorization"]);
        Assert.Equal(body, (string?)forwarded["body"]);
    }

    [Theory]
    [InlineData("/api/unknown")]
    [InlineData("/api/car/39e28766-376f-45a3-a556-c39d389d01a3")]
    [InlineData("/ads")]
    public async Task RejectsUnmatchedPaths(string path)
    {
        using var response = await client.PutAsync(path, null);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task StreamsMultipartBody()
    {
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent("image content"), "file", "car.jpg");
        using var response = await client.PostAsync("/api/ads/ad-id/images", form);
        var forwarded = await ReadJsonAsync(response);

        Assert.StartsWith("multipart/form-data;", (string?)forwarded["contentType"]);
        Assert.Contains("image content", (string?)forwarded["body"]);
    }

    [Theory]
    [InlineData("/ads/42?include=images#details", "/api/ads/42?include=images#details")]
    [InlineData("/api/ads/42", "/api/ads/42")]
    [InlineData("https://files.example.test/42", "https://files.example.test/42")]
    public async Task PreservesReachableCreatedLocation(string upstreamLocation, string gatewayLocation)
    {
        using var response = await client.PostAsync($"/api/ads?location={Uri.EscapeDataString(upstreamLocation)}", null);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal(gatewayLocation, response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task RewritesAbsoluteUpstreamLocation()
    {
        var upstreamLocation = new Uri(new Uri(upstreams["ad-service"].Urls.Single()), "/ads/42");
        using var response = await client.PostAsync($"/api/ads?location={Uri.EscapeDataString(upstreamLocation.AbsoluteUri)}", null);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("/api/ads/42", response.Headers.Location?.OriginalString);
    }

    [Theory]
    [InlineData("ad-service")]
    [InlineData("auto-catalog")]
    [InlineData("profile-service")]
    public async Task PublishesOpenApiWithGatewayServerAndPublicKeycloakUrl(string service)
    {
        using var response = await client.GetAsync($"/openapi/{service}.json");
        var document = await ReadJsonAsync(response);
        var flow = document["components"]?["securitySchemes"]?["Keycloak"]?["flows"]?["authorizationCode"];

        Assert.Equal(service, (string?)document["info"]?["title"]);
        Assert.Equal("/api", (string?)document["servers"]?[0]?["url"]);
        Assert.Equal("http://localhost:8080/realms/carsale/protocol/openid-connect/auth", (string?)flow?["authorizationUrl"]);
        Assert.Equal("http://localhost:8080/realms/carsale/protocol/openid-connect/token", (string?)flow?["tokenUrl"]);
    }

    [Fact]
    public async Task ServesSwaggerWithAllDocumentsAndPkceInProduction()
    {
        using var response = await client.GetAsync("/docs/index.html");
        response.EnsureSuccessStatusCode();
        var script = await client.GetStringAsync("/docs/index.js");

        Assert.All(Services, service => Assert.Contains($"/openapi/{service}.json", script));
        Assert.Contains("swagger-gateway", script);
        Assert.Contains("usePkceWithAuthorizationCodeGrant\":true", script);
        Assert.Contains("persistAuthorization\":true", script);
        using var callback = await client.GetAsync("/docs/oauth2-redirect.html");
        Assert.Equal(HttpStatusCode.OK, callback.StatusCode);
    }

    [Fact]
    public async Task ReportsHealthAndRecovers()
    {
        using var healthy = await client.GetAsync("/health");
        var initialStatus = await ReadJsonAsync(healthy);
        Assert.All(Services, service => Assert.Equal("healthy", (string?)initialStatus["services"]?[service]));

        unhealthyService = "auto-catalog";
        using var degraded = await client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, degraded.StatusCode);
        var status = JsonNode.Parse(await degraded.Content.ReadAsStringAsync());
        Assert.Equal("unhealthy", (string?)status?["status"]);
        Assert.Equal("unhealthy", (string?)status?["services"]?["auto-catalog"]);
        Assert.Equal("healthy", (string?)status?["services"]?["ad-service"]);
        Assert.Equal("healthy", (string?)status?["services"]?["profile-service"]);

        unhealthyService = null;
        using var recovered = await client.GetAsync("/health");
        Assert.Equal(HttpStatusCode.OK, recovered.StatusCode);
    }

    [Fact]
    public async Task ReportsUnreachableAndTimedOutServices()
    {
        await upstreams["ad-service"].StopAsync();
        slowService = "profile-service";

        using var response = await client.GetAsync("/health");
        var status = JsonNode.Parse(await response.Content.ReadAsStringAsync());

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("unreachable", (string?)status?["services"]?["ad-service"]);
        Assert.Equal("healthy", (string?)status?["services"]?["auto-catalog"]);
        Assert.Equal("timeout", (string?)status?["services"]?["profile-service"]);
    }

    private static async Task<JsonNode> ReadJsonAsync(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        return JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
    }

    private async Task<WebApplication> StartUpstreamAsync(string service)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
        var app = builder.Build();

        app.MapGet("/health", async (CancellationToken cancellationToken) =>
        {
            if (service == slowService)
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }

            return service == unhealthyService
                ? Results.Json(new { status = "Unhealthy" }, statusCode: StatusCodes.Status503ServiceUnavailable)
                : Results.Json(new { status = "Healthy" });
        });
        var openApi = $$"""
            {
              "openapi": "3.0.1",
              "info": { "title": "{{service}}", "version": "v1" },
              "paths": {},
              "components": {
                "securitySchemes": {
                  "Keycloak": {
                    "type": "oauth2",
                    "flows": { "authorizationCode": { "scopes": {} } }
                  }
                }
              }
            }
            """;
        app.MapGet("/swagger/v1/swagger.json", () => Results.Content(openApi, "application/json"));
        app.MapPost("/ads", (string location) => Results.Created(location, new { id = 42 }));
        app.Map("/{**path}", async (HttpContext context) =>
        {
            using var body = new StreamReader(context.Request.Body);
            return Results.Json(new
            {
                service,
                method = context.Request.Method,
                path = context.Request.Path.Value,
                query = context.Request.QueryString.Value ?? string.Empty,
                authorization = context.Request.Headers.Authorization.ToString(),
                contentType = context.Request.ContentType,
                body = await body.ReadToEndAsync(context.RequestAborted),
            });
        });

        await app.StartAsync();
        return app;
    }
}
