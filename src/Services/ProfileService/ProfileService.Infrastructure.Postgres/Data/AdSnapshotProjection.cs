using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ProfileService.Domain.Aggregates;
using ProfileService.Domain.ValueObjects;

namespace ProfileService.Infrastructure.Postgres.Data;

public sealed class AdSnapshotProjection(AppDbContext db)
{
    public async Task ApplyAsync(Guid ownerId, AdSnapshot snapshot, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LockOwnerAsync(ownerId, ct);
        if (await db.DeletedProfiles.AnyAsync(x => x.OwnerId == ownerId, ct))
            return;

        var profile = await db.UserProfiles.SingleOrDefaultAsync(x => x.KeycloakId == ownerId, ct);
        if (profile is null)
            await DeferAsync(ownerId, snapshot, ct);
        else
            profile.ProjectAd(snapshot);

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    internal async Task OnProfileChangeAsync(UserProfile profile, EntityState state, CancellationToken ct)
    {
        var ownerId = profile.KeycloakId;
        await LockOwnerAsync(ownerId, ct);
        if (state == EntityState.Added && await db.DeletedProfiles.AnyAsync(x => x.OwnerId == ownerId, ct))
        {
            // A registration can still hold an account read before the deletion committed.
            db.Entry(profile).State = EntityState.Detached;
            return;
        }

        var pending = await db.PendingAdSnapshots.Where(x => x.OwnerId == ownerId).ToListAsync(ct);
        if (state == EntityState.Deleted)
        {
            db.DeletedProfiles.Add(new DeletedProfile(ownerId));
        }
        else
        {
            foreach (var row in pending)
                profile.ProjectAd(JsonSerializer.Deserialize<AdSnapshot>(row.Snapshot)!);
        }

        db.PendingAdSnapshots.RemoveRange(pending);
    }

    private async Task DeferAsync(Guid ownerId, AdSnapshot snapshot, CancellationToken ct)
    {
        var pending = await db.PendingAdSnapshots.FindAsync([ownerId, snapshot.AdId], ct);
        if (pending is null)
        {
            db.PendingAdSnapshots.Add(new PendingAdSnapshot
            {
                OwnerId = ownerId,
                AdId = snapshot.AdId,
                Revision = snapshot.Revision,
                Snapshot = JsonSerializer.Serialize(snapshot),
            });
        }
        else if (pending.Revision < snapshot.Revision)
        {
            pending.Revision = snapshot.Revision;
            pending.Snapshot = JsonSerializer.Serialize(snapshot);
        }
    }

    // Row locks cannot serialize delivery with registration when the profile does not exist yet.
    private Task LockOwnerAsync(Guid ownerId, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({ownerId}::text, 0))", ct);
}