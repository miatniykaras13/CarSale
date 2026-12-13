using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using ProfileService.Application.Abstractions.IdentityProvider;
using ProfileService.Application.Dtos;

namespace ProfileService.Infrastructure.Keycloak.Services;

public class AdminKeycloakService(HttpClient keycloakClient, IOptions<KeycloakOptions> options) : IAdminKeycloakService
{
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public async Task<KeycloakAccountDto?> GetUserAsync(Guid keycloakId, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, GetUserPath(keycloakId));
        using var response = await SendAuthorizedAsync(request, cancellationToken);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            return null;

        response.EnsureSuccessStatusCode();
        UserResponse user;
        try
        {
            user = await response.Content.ReadFromJsonAsync<UserResponse>(cancellationToken)
                   ?? throw new JsonException();
        }
        catch (JsonException)
        {
            throw new InvalidDataException("Invalid Keycloak account representation.");
        }

        var numbers = user.Attributes?.GetValueOrDefault("phoneNumber");
        return new KeycloakAccountDto(
            user.Id, user.Username, user.Email, user.FirstName, user.LastName,
            numbers is [var number] ? number : null);
    }

    public async Task CheckAvailabilityAsync(CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{GetUsersPath()}?max=1");
        using var response = await SendAuthorizedAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
    }

    public async Task DeleteUserAsync(Guid keycloakId, CancellationToken cancellationToken = default)
    {
        if (keycloakId == Guid.Empty)
            throw new ArgumentException("Keycloak ID must be a non-empty GUID.", nameof(keycloakId));

        using var request = new HttpRequestMessage(HttpMethod.Delete, GetUserPath(keycloakId));
        using var response = await SendAuthorizedAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
    }

    public async Task UpdateUserAsync(
        Guid keycloakId,
        UpdateKeycloakProfileDto profile,
        CancellationToken cancellationToken = default)
    {
        if (keycloakId == Guid.Empty)
            throw new ArgumentException("Keycloak ID must be a non-empty GUID.", nameof(keycloakId));

        ArgumentNullException.ThrowIfNull(profile);

        if (profile is { Name: null, Surname: null, Email: null, Username: null })
            throw new ArgumentException("At least one profile field must be provided.", nameof(profile));

        var user = new
        {
            FirstName = profile.Name,
            LastName = profile.Surname,
            profile.Email,
            profile.Username,
        };

        using var request = new HttpRequestMessage(HttpMethod.Put, GetUserPath(keycloakId));
        request.Content = JsonContent.Create(user, options: _jsonOptions);
        using var response = await SendAuthorizedAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
    }

    private string GetUsersPath() => $"admin/realms/{Uri.EscapeDataString(options.Value.Realm)}/users";

    private string GetUserPath(Guid keycloakId) => $"{GetUsersPath()}/{keycloakId}";

    private async Task<HttpResponseMessage> SendAuthorizedAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        try
        {
            var accessToken = await GetAccessTokenAsync(cancellationToken);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        }
        catch (Exception) when (request.Method == HttpMethod.Get)
        {
            // Token acquisition is shared by all account reads. Do not retain response details.
            throw new KeycloakTokenException();
        }

        return await keycloakClient.SendAsync(request, cancellationToken);
    }

    private async Task<string> GetAccessTokenAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value;
        using var credentials = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials",
            ["client_id"] = settings.AdminClientId,
            ["client_secret"] = settings.AdminClientSecret,
        });

        using var response = await keycloakClient.PostAsync(
            $"realms/{Uri.EscapeDataString(settings.Realm)}/protocol/openid-connect/token",
            credentials,
            cancellationToken);
        response.EnsureSuccessStatusCode();

        var token = await response.Content.ReadFromJsonAsync<AccessTokenResponse>(
            cancellationToken: cancellationToken);

        if (string.IsNullOrWhiteSpace(token?.AccessToken))
            throw new InvalidOperationException("Keycloak did not return an access token.");

        return token.AccessToken;
    }

    private sealed record UserResponse(
        Guid Id,
        string? Username,
        string? Email,
        string? FirstName,
        string? LastName,
        Dictionary<string, string[]>? Attributes);

    private sealed record AccessTokenResponse([property: JsonPropertyName("access_token")] string AccessToken);
}
