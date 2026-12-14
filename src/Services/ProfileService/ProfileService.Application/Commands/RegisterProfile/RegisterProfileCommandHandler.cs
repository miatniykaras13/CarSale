using BuildingBlocks.CQRS;
using BuildingBlocks.Errors;
using CSharpFunctionalExtensions;
using Microsoft.EntityFrameworkCore;
using ProfileService.Application.Abstractions.Data;
using ProfileService.Application.Abstractions.IdentityProvider;
using ProfileService.Application.Dtos;
using ProfileService.Domain.Aggregates;
using ProfileService.Domain.ValueObjects;

namespace ProfileService.Application.Commands.RegisterProfile;

public sealed class RegisterProfileCommandHandler(
    IAppDbContext dbContext,
    IAdminKeycloakService keycloak) : ICommandHandler<RegisterProfileCommand, Result<Guid, List<Error>>>
{
    public async Task<Result<Guid, List<Error>>> Handle(
        RegisterProfileCommand command,
        CancellationToken cancellationToken)
    {
        var existingId = await dbContext.UserProfiles
            .Where(x => x.KeycloakId == command.KeycloakId)
            .Select(x => (Guid?)x.Id)
            .SingleOrDefaultAsync(cancellationToken);

        if (existingId.HasValue)
            return Result.Success<Guid, List<Error>>(existingId.Value);

        KeycloakAccountDto? account;
        try
        {
            account = await keycloak.GetUserAsync(command.KeycloakId, cancellationToken);
        }
        catch (InvalidDataException)
        {
            return Result.Failure<Guid, List<Error>>(Error.Validation("profile", "Invalid Keycloak account data."));
        }

        if (account is null)
            return Result.Failure<Guid, List<Error>>(Error.NotFound("account", "Keycloak account not found."));

        if (account.Id != command.KeycloakId || account.Email is null || account.PhoneNumber is null ||
            account.Username is null || account.FirstName is null || account.LastName is null)
            return Result.Failure<Guid, List<Error>>(Error.Validation("profile", "Invalid Keycloak account data."));

        var email = Email.Of(account.Email);
        if (email.IsFailure)
            return Result.Failure<Guid, List<Error>>(email.Error);

        var phone = PhoneNumber.Of(account.PhoneNumber);
        if (phone.IsFailure)
            return Result.Failure<Guid, List<Error>>(phone.Error);

        var profile = UserProfile.Create(
            account.Id, email.Value, account.Username, account.FirstName, account.LastName, phone.Value);
        if (profile.IsFailure)
            return Result.Failure<Guid, List<Error>>(profile.Error);

        var existing = await CheckRegistrationAsync(account.Id, account.Username, cancellationToken);
        if (existing.HasValue)
            return existing.Value;

        dbContext.UserProfiles.Add(profile.Value);
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            return Result.Success<Guid, List<Error>>(profile.Value.Id);
        }
        catch (DbUpdateException)
        {
            // Another registration may have committed between the check and the insert.
            existing = await CheckRegistrationAsync(account.Id, account.Username, cancellationToken);
            if (existing.HasValue)
                return existing.Value;

            throw;
        }
    }

    private async Task<Result<Guid, List<Error>>?> CheckRegistrationAsync(
        Guid keycloakId,
        string username,
        CancellationToken cancellationToken)
    {
        var existing = await dbContext.UserProfiles
            .Where(x => x.KeycloakId == keycloakId || x.Username == username)
            .OrderByDescending(x => x.KeycloakId == keycloakId)
            .Select(x => new { x.Id, x.KeycloakId })
            .FirstOrDefaultAsync(cancellationToken);

        if (existing is null)
            return null;

        return existing.KeycloakId == keycloakId
            ? Result.Success<Guid, List<Error>>(existing.Id)
            : Result.Failure<Guid, List<Error>>(Error.Conflict("username", "Username is already in use."));
    }
}
