using Microsoft.EntityFrameworkCore;

namespace ProfileService.Infrastructure.Postgres.Data;

[PrimaryKey(nameof(OwnerId), nameof(AdId))]
internal sealed class PendingAdSnapshot
{
    public required Guid OwnerId { get; init; }

    public required string AdId { get; init; }

    public required long Revision { get; set; }

    public required string Snapshot { get; set; }
}

[PrimaryKey(nameof(OwnerId))]
internal sealed record DeletedProfile(Guid OwnerId);