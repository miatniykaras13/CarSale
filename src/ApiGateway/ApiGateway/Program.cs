using ApiGateway;
using Yarp.ReverseProxy.Transforms;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddReverseProxy()
    .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"))
    .AddTransforms(context => context.AddResponseTransform(CreatedLocationTransform.Apply));

builder.Services.AddHttpClient<GatewayUpstreams>(client =>
    {
        client.Timeout = TimeSpan.FromSeconds(3);
    })
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
    {
        AllowAutoRedirect = false,
        UseProxy = false,
    });

var app = builder.Build();

app.UseSwaggerUI(options =>
{
    options.RoutePrefix = "docs";
    options.OAuthClientId(app.Configuration["Keycloak:SwaggerClientId"]);
    options.OAuthUsePkce();
    options.OAuthScopes("openid", "profile");
    options.EnablePersistAuthorization();

    foreach (var (service, name) in GatewayUpstreams.Services)
    {
        options.SwaggerEndpoint($"/openapi/{service}.json", name);
    }
});

app.MapGet("/openapi/{service}.json", GatewayEndpoints.GetOpenApiAsync);
app.MapGet("/health", GatewayEndpoints.GetHealthAsync);
app.MapReverseProxy();

app.Run();
