using BuildingBlocks.CQRS;
using ProfileService.Application.Abstractions.Data;
using ProfileService.Application.Abstractions.IdentityProvider;
using ProfileService.Domain.Aggregates;
using ProfileService.Domain.ValueObjects;

namespace ProfileService.Application.Commands.RegisterProfile;

public sealed class RegisterProfileCommandHandler(
    IProfileRegistrationStore store,
    IAdminKeycloakService keycloak) : ICommandHandler<RegisterProfileCommand, RegistrationResult>
{
    public async Task<RegistrationResult> Handle(RegisterProfileCommand command, CancellationToken cancellationToken)
    {
        if (await store.ExistsAsync(command.KeycloakId, cancellationToken))
            return RegistrationResult.Completed;

        var account = await keycloak.GetUserAsync(command.KeycloakId, cancellationToken);
        if (account is null)
            return RegistrationResult.AccountMissing;

        if (account.Id != command.KeycloakId || account.Email is null || account.PhoneNumber is null ||
            account.Username is null || account.FirstName is null || account.LastName is null)
            return RegistrationResult.InvalidProfile;

        var email = Email.Of(account.Email);
        var phone = PhoneNumber.Of(account.PhoneNumber);
        if (email.IsFailure || phone.IsFailure)
            return RegistrationResult.InvalidProfile;

        var profile = UserProfile.Create(
            account.Id, email.Value, account.Username, account.FirstName, account.LastName, phone.Value);
        if (profile.IsFailure)
            return RegistrationResult.InvalidProfile;

        return await store.TryCreateAsync(profile.Value, cancellationToken)
            ? RegistrationResult.Completed
            : RegistrationResult.UsernameConflict;
    }
}
