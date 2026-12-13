using BuildingBlocks.CQRS;

namespace ProfileService.Application.Commands.RegisterProfile;

public sealed record RegisterProfileCommand(Guid KeycloakId) : ICommand<RegistrationResult>;

public enum RegistrationResult
{
    Completed,
    AccountMissing,
    InvalidProfile,
    UsernameConflict,
}
