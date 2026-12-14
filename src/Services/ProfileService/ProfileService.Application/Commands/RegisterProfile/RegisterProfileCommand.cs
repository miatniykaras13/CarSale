using BuildingBlocks.CQRS;
using BuildingBlocks.Errors;
using CSharpFunctionalExtensions;

namespace ProfileService.Application.Commands.RegisterProfile;

public sealed record RegisterProfileCommand(Guid KeycloakId) : ICommand<Result<Guid, List<Error>>>;
