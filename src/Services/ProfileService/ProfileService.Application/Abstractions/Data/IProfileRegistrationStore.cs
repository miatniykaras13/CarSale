using ProfileService.Domain.Aggregates;

namespace ProfileService.Application.Abstractions.Data;

public interface IProfileRegistrationStore
{
    Task<bool> ExistsAsync(Guid keycloakId, CancellationToken cancellationToken);

    Task<bool> TryCreateAsync(UserProfile profile, CancellationToken cancellationToken);
}
