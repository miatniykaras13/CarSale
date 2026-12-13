using Microsoft.EntityFrameworkCore;
using Npgsql;
using ProfileService.Application.Abstractions.Data;
using ProfileService.Domain.Aggregates;

namespace ProfileService.Infrastructure.Postgres.Data;

internal sealed class ProfileRegistrationStore(IAppDbContext context) : IProfileRegistrationStore
{
    public Task<bool> ExistsAsync(Guid keycloakId, CancellationToken cancellationToken) =>
        context.UserProfiles.AnyAsync(x => x.KeycloakId == keycloakId, cancellationToken);

    public async Task<bool> TryCreateAsync(UserProfile profile, CancellationToken cancellationToken)
    {
        context.UserProfiles.Add(profile);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException
               { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: "IX_UserProfiles_KeycloakId" or "IX_UserProfiles_Username" })
        {
            // Either index may reject a concurrent delivery of the same account.
            return await ExistsAsync(profile.KeycloakId, cancellationToken);
        }
    }
}
