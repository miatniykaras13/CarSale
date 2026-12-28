using BuildingBlocks.Messaging.Events.AdService;
using Microsoft.EntityFrameworkCore;

namespace AdService.Infrastructure.Postgres.Data;

public sealed class AdSummaryOutbox(AppDbContext db)
{
    // EnsureCreated databases have no migration history. Install once after seeding, under
    // the same transaction as the backfill, including existing installations.
    public static async Task InstallAsync(AppDbContext db, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlRawAsync(
            """
            SELECT pg_advisory_xact_lock(hashtext('AdSummaryOutbox'));
            DO $install$
            BEGIN
                IF to_regclass('"AdSummaryOutbox"') IS NOT NULL THEN
                    RETURN;
                END IF;

                CREATE TABLE "AdSummaryOutbox" (
                    "AdId" uuid PRIMARY KEY REFERENCES "Ads"("Id") ON DELETE CASCADE,
                    "Revision" bigint NOT NULL DEFAULT 1,
                    "Pending" boolean NOT NULL DEFAULT true
                );
                CREATE INDEX "IX_AdSummaryOutbox_Pending" ON "AdSummaryOutbox" ("AdId") WHERE "Pending";

                CREATE FUNCTION queue_ad_summary() RETURNS trigger LANGUAGE plpgsql AS $trigger$
                DECLARE
                    ad_id uuid;
                BEGIN
                    IF TG_TABLE_NAME = 'Ads' THEN
                        ad_id := NEW."Id";
                    ELSE
                        ad_id := COALESCE(NEW."AdId", OLD."AdId");
                    END IF;

                    INSERT INTO "AdSummaryOutbox" ("AdId")
                    SELECT "Id" FROM "Ads" WHERE "Id" = ad_id
                    ON CONFLICT ("AdId") DO UPDATE
                    SET "Revision" = "AdSummaryOutbox"."Revision" + 1, "Pending" = true;
                    RETURN NULL;
                END;
                $trigger$;

                CREATE TRIGGER queue_summary AFTER INSERT OR UPDATE ON "Ads"
                    FOR EACH ROW EXECUTE FUNCTION queue_ad_summary();
                CREATE TRIGGER queue_summary AFTER INSERT OR UPDATE OR DELETE ON "SellerContacts"
                    FOR EACH ROW EXECUTE FUNCTION queue_ad_summary();
                CREATE TRIGGER queue_summary AFTER INSERT OR UPDATE OR DELETE ON "CarSnapshots"
                    FOR EACH ROW EXECUTE FUNCTION queue_ad_summary();
                CREATE TRIGGER queue_summary AFTER INSERT OR UPDATE OR DELETE ON "AdPrices"
                    FOR EACH ROW EXECUTE FUNCTION queue_ad_summary();

                INSERT INTO "AdSummaryOutbox" ("AdId") SELECT "Id" FROM "Ads";
            END;
            $install$;
            """, ct);
        await tx.CommitAsync(ct);
    }

    // One statement reads both the revision and the committed summary from the same MVCC snapshot.
    public Task<List<AdSummaryChanged>> ReadBatchAsync(CancellationToken ct)
    {
        var pending = db.Database.SqlQueryRaw<PendingAd>(
            """SELECT "AdId", "Revision" FROM "AdSummaryOutbox" WHERE "Pending" ORDER BY "AdId" LIMIT 100""");

        return (from row in pending
                join ad in db.Ads.AsNoTracking() on row.AdId equals ad.Id
                select new AdSummaryChanged(
                    ad.Seller.SellerId,
                    ad.Id,
                    row.Revision,
                    ad.Status.ToString(),
                    ad.Title,
                    ad.Seller.DisplayName,
                    ad.Seller.PhoneNumber == null ? null : ad.Seller.PhoneNumber.E164,
                    ad.Car == null ? null : new AdSummaryCar(
                        ad.Car.Brand!.Name,
                        ad.Car.Model!.Name,
                        ad.Car.Generation!.Name,
                        ad.Car.Year,
                        ad.Car.DriveType!.Name,
                        ad.Car.TransmissionType!.Name,
                        ad.Car.Engine == null ? null : (double?)ad.Car.Engine.Volume,
                        ad.Car.Engine!.FuelType.Name,
                        ad.Car.BodyType!.Name),
                    ad.Price == null ? null : new AdSummaryPrice(ad.Price.Amount, ad.Price.Currency.CurrencyCode)))
            .ToListAsync(ct);
    }

    public Task<int> AcknowledgeAsync(AdSummaryChanged message, CancellationToken ct) =>
        db.Database.ExecuteSqlAsync(
            $"""
            UPDATE "AdSummaryOutbox" SET "Pending" = false
            WHERE "AdId" = {message.AdId} AND "Revision" = {message.Revision}
            """, ct);

    private sealed record PendingAd(Guid AdId, long Revision);
}