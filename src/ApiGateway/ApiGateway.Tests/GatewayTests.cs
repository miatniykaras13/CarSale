using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using FluentAssertions;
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

        ((string?)forwarded["service"]).Should().Be(service);
        ((string?)forwarded["path"]).Should().Be(upstreamPath);
        ((string?)forwarded["query"]).Should().Be(new Uri(client.BaseAddress!, path).Query);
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

        ((string?)forwarded["service"]).Should().Be("auto-catalog");
        ((string?)forwarded["method"]).Should().Be("PUT");
        ((string?)forwarded["path"]).Should().Be($"/cars/{carId}");
        ((string?)forwarded["authorization"]).Should().Be("Bearer test-token");
        ((string?)forwarded["body"]).Should().Be(body);
    }

    [Theory]
    [InlineData("/api/unknown")]
    [InlineData("/api/car/39e28766-376f-45a3-a556-c39d389d01a3")]
    [InlineData("/ads")]
    public async Task RejectsUnmatchedPaths(string path)
    {
        using var response = await client.PutAsync(path, null);
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task StreamsMultipartBody()
    {
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent("image content"), "file", "car.jpg");
        using var response = await client.PostAsync("/api/ads/ad-id/images", form);
        var forwarded = await ReadJsonAsync(response);

        ((string?)forwarded["contentType"]).Should().StartWith("multipart/form-data;");
        ((string?)forwarded["body"]).Should().Contain("image content");
    }

    [Theory]
    [InlineData("/ads/42?include=images#details", "/api/ads/42?include=images#details")]
    [InlineData("/api/ads/42", "/api/ads/42")]
    [InlineData("https://files.example.test/42", "https://files.example.test/42")]
    public async Task PreservesReachableCreatedLocation(string upstreamLocation, string gatewayLocation)
    {
        using var response = await client.PostAsync($"/api/ads?location={Uri.EscapeDataString(upstreamLocation)}", null);

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        (response.Headers.Location?.OriginalString).Should().Be(gatewayLocation);
    }

    [Fact]
    public async Task RewritesAbsoluteUpstreamLocation()
    {
        var upstreamLocation = new Uri(new Uri(upstreams["ad-service"].Urls.Single()), "/ads/42");
        using var response = await client.PostAsync($"/api/ads?location={Uri.EscapeDataString(upstreamLocation.AbsoluteUri)}", null);

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        (response.Headers.Location?.OriginalString).Should().Be("/api/ads/42");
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

        ((string?)document["info"]?["title"]).Should().Be(service);
        ((string?)document["servers"]?[0]?["url"]).Should().Be("/api");
        ((string?)flow?["authorizationUrl"]).Should().Be("http://localhost:8080/realms/carsale/protocol/openid-connect/auth");
        ((string?)flow?["tokenUrl"]).Should().Be("http://localhost:8080/realms/carsale/protocol/openid-connect/token");
    }

    [Fact]
    public async Task ServesSwaggerWithAllDocumentsAndPkceInProduction()
    {
        using var response = await client.GetAsync("/docs/index.html");
        response.IsSuccessStatusCode.Should().BeTrue();
        var script = await client.GetStringAsync("/docs/index.js");

        script.Should().ContainAll(Services.Select(service => $"/openapi/{service}.json"));
        script.Should().Contain("swagger-gateway");
        script.Should().Contain("usePkceWithAuthorizationCodeGrant\":true");
        script.Should().Contain("persistAuthorization\":true");
        using var callback = await client.GetAsync("/docs/oauth2-redirect.html");
        callback.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ReportsHealthAndRecovers()
    {
        using var healthy = await client.GetAsync("/health");
        var initialStatus = await ReadJsonAsync(healthy);
        Services.Select(service => (string?)initialStatus["services"]?[service])
            .Should().OnlyContain(status => status == "healthy");

        unhealthyService = "auto-catalog";
        using var degraded = await client.GetAsync("/health");
        degraded.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        var status = JsonNode.Parse(await degraded.Content.ReadAsStringAsync());
        ((string?)status?["status"]).Should().Be("unhealthy");
        ((string?)status?["services"]?["auto-catalog"]).Should().Be("unhealthy");
        ((string?)status?["services"]?["ad-service"]).Should().Be("healthy");
        ((string?)status?["services"]?["profile-service"]).Should().Be("healthy");

        unhealthyService = null;
        using var recovered = await client.GetAsync("/health");
        recovered.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ReportsUnreachableAndTimedOutServices()
    {
        await upstreams["ad-service"].StopAsync();
        slowService = "profile-service";

        using var response = await client.GetAsync("/health");
        var status = JsonNode.Parse(await response.Content.ReadAsStringAsync());

        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        ((string?)status?["services"]?["ad-service"]).Should().Be("unreachable");
        ((string?)status?["services"]?["auto-catalog"]).Should().Be("healthy");
        ((string?)status?["services"]?["profile-service"]).Should().Be("timeout");
    }

    private static async Task<JsonNode> ReadJsonAsync(HttpResponseMessage response)
    {
        response.IsSuccessStatusCode.Should().BeTrue();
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
