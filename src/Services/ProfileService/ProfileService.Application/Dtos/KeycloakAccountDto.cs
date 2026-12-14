namespace ProfileService.Application.Dtos;

public sealed record KeycloakAccountDto(
    Guid Id,
    string? Username,
    string? Email,
    string? FirstName,
    string? LastName,
    string? PhoneNumber);
