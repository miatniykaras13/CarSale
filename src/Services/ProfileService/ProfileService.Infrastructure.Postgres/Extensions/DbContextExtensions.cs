using BuildingBlocks.Seeding;
using Microsoft.EntityFrameworkCore;
using ProfileService.Domain.Aggregates;
using ProfileService.Domain.ValueObjects;

namespace ProfileService.Infrastructure.Postgres.Extensions;

public static class DbContextExtensions
{
    public static void SeedDatabase(this DbContextOptionsBuilder optionsBuilder)
    {
        optionsBuilder
            .UseSeeding((context, _) =>
            {
                var profiles = context.Set<UserProfile>();
                if (profiles.Any())
                    return;

                profiles.AddRange(DemoSeller.All.Select(CreateProfile));
                context.SaveChanges();
            })
            .UseAsyncSeeding(async (context, _, cancellationToken) =>
            {
                var profiles = context.Set<UserProfile>();
                if (await profiles.AnyAsync(cancellationToken))
                    return;

                profiles.AddRange(DemoSeller.All.Select(CreateProfile));
                await context.SaveChangesAsync(cancellationToken);
            });
    }

    private static UserProfile CreateProfile(DemoSeller seller)
    {
        var profile = UserProfile.Create(
            seller.KeycloakId,
            Email.Of(seller.Email).Value,
            seller.Username,
            seller.FirstName,
            seller.LastName,
            PhoneNumber.Of(seller.Phone).Value).Value;

        profile.CreatedAt = DateTimeOffset.FromUnixTimeMilliseconds(1772611200000).UtcDateTime;
        profile.UpdatedAt = profile.CreatedAt;
        return profile;
    }
}
