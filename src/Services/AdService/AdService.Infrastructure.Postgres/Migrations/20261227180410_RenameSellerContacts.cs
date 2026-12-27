using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AdService.Infrastructure.Postgres.Migrations
{
    /// <inheritdoc />
    public partial class RenameSellerContacts : Migration
    {
        private const string UpgradeSql = """
            DO $$
            BEGIN
                PERFORM pg_advisory_xact_lock(hashtext('CarSale.AdService.RenameSellerContacts'));
                IF to_regclass('"SellerSnapshots"') IS NOT NULL THEN
                    ALTER TABLE "SellerSnapshots" RENAME TO "SellerContacts";
                    ALTER TABLE "SellerContacts" RENAME CONSTRAINT "PK_SellerSnapshots" TO "PK_SellerContacts";
                    ALTER TABLE "SellerContacts" RENAME CONSTRAINT "FK_SellerSnapshots_Ads_AdId" TO "FK_SellerContacts_Ads_AdId";
                    ALTER INDEX "IX_SellerSnapshots_AdId" RENAME TO "IX_SellerContacts_AdId";
                    ALTER TABLE "SellerContacts" ADD COLUMN IF NOT EXISTS "PhoneNumber_E164" text;
                    ALTER TABLE "SellerContacts" DROP COLUMN "ImageId", DROP COLUMN "RegistrationDate";
                END IF;
            END $$;
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(UpgradeSql);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The removed values cannot be recovered. Defaults restore the old shape for existing rows only.
            migrationBuilder.Sql("""
                ALTER TABLE "SellerContacts" RENAME TO "SellerSnapshots";
                ALTER TABLE "SellerSnapshots" RENAME CONSTRAINT "PK_SellerContacts" TO "PK_SellerSnapshots";
                ALTER TABLE "SellerSnapshots" RENAME CONSTRAINT "FK_SellerContacts_Ads_AdId" TO "FK_SellerSnapshots_Ads_AdId";
                ALTER INDEX "IX_SellerContacts_AdId" RENAME TO "IX_SellerSnapshots_AdId";
                ALTER TABLE "SellerSnapshots"
                    ADD COLUMN "ImageId" uuid NOT NULL DEFAULT '00000000-0000-0000-0000-000000000000',
                    ADD COLUMN "RegistrationDate" timestamp with time zone NOT NULL DEFAULT '1970-01-01T00:00:00Z';
                ALTER TABLE "SellerSnapshots"
                    ALTER COLUMN "ImageId" DROP DEFAULT,
                    ALTER COLUMN "RegistrationDate" DROP DEFAULT;
                """);
        }
    }
}
