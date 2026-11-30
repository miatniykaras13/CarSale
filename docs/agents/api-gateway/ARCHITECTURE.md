# API Gateway architecture

## Public REST requests

[Program.cs](../../../src/ApiGateway/ApiGateway/Program.cs) loads the YARP routes and clusters from [appsettings.json](../../../src/ApiGateway/ApiGateway/appsettings.json). The gateway accepts client HTTPS requests under `/api`, removes that prefix, and forwards requests over HTTP to the matching service on the Compose network. The destination service validates bearer tokens and enforces its endpoint authorization policies. The gateway forwards the query string and body, including multipart uploads. The [response transform](../../../src/ApiGateway/ApiGateway/CreatedLocationTransform.cs) rewrites service-local `201 Created` resource links in `Location` so clients can follow them through `/api`.

When changing a REST endpoint, check its public path against the YARP route configuration. Follow the affected service index for controller or endpoint contracts and authorization rules. See [Ad Service](../ad-service/README.md), [Auto Catalog](../auto-catalog/README.md), or [Profile Service](../profile-service/README.md).

[Docker Compose](../../../docker-compose.yml) defines the containers. The [development override](../../../docker-compose.override.yml) publishes the gateway's HTTPS port and configures its health dependencies. [Internal service communication](../../../README.md#communication-between-services) uses service addresses and the File Management gRPC contract.

## Swagger and identity

Clients obtain tokens from Keycloak. The shared Swagger UI at `/docs` uses the `swagger-gateway` client from the [Keycloak realm export](../../../keycloak/realm/realm-export.json) with Authorization Code and PKCE. [GatewayEndpoints.cs](../../../src/ApiGateway/ApiGateway/GatewayEndpoints.cs) serves each REST service's OpenAPI document at `/openapi/{service}.json`, sets the API server to `/api`, and uses the configured public Keycloak realm URL for OAuth.

## Health

The public `GET /health` checks the three upstream health endpoints in parallel. The gateway returns `200` when all three are healthy and `503` when any is unhealthy, unreachable, or times out. The response includes a status for each service.
