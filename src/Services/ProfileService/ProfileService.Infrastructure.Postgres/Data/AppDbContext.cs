using System.Reflection;
using Microsoft.EntityFrameworkCore;
using ProfileService.Application.Abstractions.Data;
using ProfileService.Domain.Aggregates;

namespace ProfileService.Infrastructure.Postgres.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options), IAppDbContext
{
    public DbSet<UserProfile> UserProfiles { get; set; }

    internal DbSet<PendingAdSnapshot> PendingAdSnapshots => Set<PendingAdSnapshot>();

    internal DbSet<DeletedProfile> DeletedProfiles => Set<DeletedProfile>();

    public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        var changes = ChangeTracker.Entries<UserProfile>()
            .Where(x => x.State is EntityState.Added or EntityState.Deleted)
            .OrderBy(x => x.Entity.KeycloakId)
            .ToList();

        if (changes.Count == 0 || !Database.IsNpgsql())
            return await base.SaveChangesAsync(cancellationToken);

        await using var transaction = Database.CurrentTransaction is null
            ? await Database.BeginTransactionAsync(cancellationToken)
            : null;

        var projection = new AdSnapshotProjection(this);
        foreach (var change in changes)
            await projection.OnProfileChangeAsync(change.Entity, change.State, cancellationToken);

        var count = await base.SaveChangesAsync(cancellationToken);
        if (transaction is not null)
            await transaction.CommitAsync(cancellationToken);

        return count;
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(Assembly.GetExecutingAssembly());
        base.OnModelCreating(modelBuilder);
    }
}
