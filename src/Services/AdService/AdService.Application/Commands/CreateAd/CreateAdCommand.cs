namespace AdService.Application.Commands.CreateAd;

public record CreateAdCommand(Guid UserId, string DisplayName, string PhoneNumber)
    : ICommand<Result<CreateAdResponse, List<Error>>>;
