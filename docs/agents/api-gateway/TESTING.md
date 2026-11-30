# API Gateway testing

## Run automated checks

Run from the repository root with the .NET 9 SDK.

```sh
dotnet test ./src/ApiGateway/ApiGateway.Tests/ApiGateway.Tests.csproj
```

[GatewayTests.cs](../../../src/ApiGateway/ApiGateway.Tests/GatewayTests.cs) starts local HTTP test servers for the three upstreams. The suite checks route matching and prefix removal, bearer token and body forwarding, multipart uploads, `201 Created` links, Swagger documents, and aggregate health. The [.NET CI workflow](../../../.github/workflows/dotnet.yml) runs the same project.

For changes that affect a service's public API, run the relevant [Ad Service](../ad-service/TESTING.md), [Auto Catalog](../auto-catalog/TESTING.md), or [Profile Service](../profile-service/TESTING.md) checks as well.

## Exercise Swagger and authorization

1. Start a disposable development stack with the [Compose instructions](../../../README.md#how-to-run). Open the [shared Swagger UI](../../../README.md#api-requests-and-swagger) and confirm that all three OpenAPI documents load without signing in.
2. Expect `200` from `GET /api/brands` and `401` from `GET /api/profiles/me` without a token.
3. Select **Authorize** once with an account that has a seeded profile. Expect `200` from `GET /api/profiles/me` using **Try it out**. Switch between documents and confirm the authorization persists and requests use `/api`.
4. With a valid token for an account that lacks the catalog admin role, send a valid `PUT /api/cars/{id}` request for an existing car and expect `403`.

## Check aggregate health

1. Send `GET /health` to the gateway without a token. Expect `200` and three healthy service statuses.
2. Run `docker compose stop autocatalog.web` and repeat the request. Expect `503` with `auto-catalog` reported as unavailable and the other two services healthy.
3. Run `docker compose start autocatalog.web`. Once Auto Catalog is healthy, repeat the request and expect `200`.
