namespace ProfileService.Infrastructure.Keycloak;

public sealed class KeycloakTokenException() : Exception("Keycloak service token unavailable.");
