using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PayGuard.Identity.Migrations
{
    /// <inheritdoc />
    /// <summary>
    /// Consolidates the legacy dual escrow identifiers (EscrowId + BuyerEscrowId)
    /// into a single EscrowIdentityId per user (EscrowID_Hardening spec §2.1, §38):
    /// buyer/seller are transaction roles, not separate identities.
    ///
    /// Canonical value = legacy BuyerEscrowId when present (that is the identifier
    /// users shared with counterparties to lock DIRECTED escrow links), falling back
    /// to the legacy seller EscrowId. Backfill happens BEFORE the old columns are
    /// dropped, and index drops use IF EXISTS so the migration applies both to
    /// databases bootstrapped by raw SQL (no unique indexes) and EF-migrated ones.
    /// </summary>
    public partial class ConsolidateEscrowIdentity : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Tolerate databases where these indexes never existed (raw-SQL bootstrap).
            migrationBuilder.Sql("DROP INDEX IF EXISTS identity.\"IX_AspNetUsers_BuyerEscrowId\"");
            migrationBuilder.Sql("DROP INDEX IF EXISTS identity.\"IX_AspNetUsers_EscrowId\"");

            migrationBuilder.AddColumn<string>(
                name: "EscrowIdentityId",
                schema: "identity",
                table: "AspNetUsers",
                type: "character varying(9)",
                maxLength: 9,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CredentialVersion",
                schema: "identity",
                table: "AspNetUsers",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            // Backfill the single canonical identity BEFORE dropping the legacy columns.
            // The two legacy columns were always minted together, so BuyerEscrowId is a
            // safe primary source (it is what buyers shared to lock directed links).
            // Extremely unlikely cross-column collisions between different users would
            // surface here as a unique-constraint failure on the index below and require
            // manual resolution (regenerate the colliding row's identity).
            //
            // The legacy source columns only exist on databases bootstrapped before the
            // consolidation (raw-SQL bootstrap / earlier out-of-band history). A fresh
            // EF-migrated database never had them, so the backfill is gated on their
            // existence: nothing to consolidate there. Without the gate the UPDATE fails
            // with 42703 (column does not exist) and every fresh database fails to boot.
            //
            // Legacy seed rows may carry out-of-band placeholder identifiers longer than
            // the 9-character escrow-identity format; those cannot fit the new column, so
            // they are left NULL and the KYC/profile self-heal mints a fresh canonical ID
            // on the user's next read instead of failing the migration with
            // "value too long for type character varying(9)".
            migrationBuilder.Sql(@"
                DO $EF$
                BEGIN
                    IF EXISTS (SELECT 1 FROM information_schema.columns
                               WHERE table_schema = 'identity'
                                 AND table_name = 'AspNetUsers'
                                 AND column_name = 'BuyerEscrowId')
                       AND EXISTS (SELECT 1 FROM information_schema.columns
                               WHERE table_schema = 'identity'
                                 AND table_name = 'AspNetUsers'
                                 AND column_name = 'EscrowId')
                    THEN
                        UPDATE identity.""AspNetUsers""
                        SET ""EscrowIdentityId"" = CASE
                                WHEN LENGTH(COALESCE(""BuyerEscrowId"", '')) <= 9
                                     AND COALESCE(NULLIF(""BuyerEscrowId"", ''), NULLIF(""EscrowId"", '')) IS NOT NULL
                                    THEN COALESCE(NULLIF(""BuyerEscrowId"", ''), NULLIF(""EscrowId"", ''))
                                WHEN LENGTH(COALESCE(""EscrowId"", '')) <= 9
                                     AND NULLIF(""EscrowId"", '') IS NOT NULL
                                    THEN NULLIF(""EscrowId"", '')
                                ELSE NULL
                            END
                        WHERE ""EscrowIdentityId"" IS NULL
                          AND (COALESCE(""BuyerEscrowId"", ""EscrowId"") IS NOT NULL);
                    ELSIF EXISTS (SELECT 1 FROM information_schema.columns
                               WHERE table_schema = 'identity'
                                 AND table_name = 'AspNetUsers'
                                 AND column_name = 'EscrowId')
                    THEN
                        UPDATE identity.""AspNetUsers""
                        SET ""EscrowIdentityId"" = CASE
                                WHEN LENGTH(COALESCE(""EscrowId"", '')) <= 9
                                     AND NULLIF(""EscrowId"", '') IS NOT NULL
                                    THEN NULLIF(""EscrowId"", '')
                                ELSE NULL
                            END
                        WHERE ""EscrowIdentityId"" IS NULL
                          AND ""EscrowId"" IS NOT NULL;
                    END IF;
                    -- Neither legacy column exists (fresh database): nothing to backfill.
                END $EF$;
            ");

            migrationBuilder.Sql(@"
                ALTER TABLE identity.""AspNetUsers""
                DROP COLUMN IF EXISTS ""BuyerEscrowId"",
                DROP COLUMN IF EXISTS ""EscrowId""");

            migrationBuilder.CreateIndex(
                name: "IX_AspNetUsers_EscrowIdentityId",
                schema: "identity",
                table: "AspNetUsers",
                column: "EscrowIdentityId",
                unique: true,
                filter: "\"EscrowIdentityId\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_AspNetUsers_EscrowIdentityId",
                schema: "identity",
                table: "AspNetUsers");

            migrationBuilder.Sql(@"
                ALTER TABLE identity.""AspNetUsers""
                ADD COLUMN IF NOT EXISTS ""EscrowId"" character varying(9),
                ADD COLUMN IF NOT EXISTS ""BuyerEscrowId"" character varying(9)");

            // Best-effort restore: the legacy seller id regains the canonical value.
            migrationBuilder.Sql(@"
                UPDATE identity.""AspNetUsers""
                SET ""EscrowId"" = ""EscrowIdentityId""
                WHERE ""EscrowId"" IS NULL");

            migrationBuilder.DropColumn(
                name: "CredentialVersion",
                schema: "identity",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "EscrowIdentityId",
                schema: "identity",
                table: "AspNetUsers");

            migrationBuilder.CreateIndex(
                name: "IX_AspNetUsers_EscrowId",
                schema: "identity",
                table: "AspNetUsers",
                column: "EscrowId",
                unique: true,
                filter: "\"EscrowId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AspNetUsers_BuyerEscrowId",
                schema: "identity",
                table: "AspNetUsers",
                column: "BuyerEscrowId",
                unique: true,
                filter: "\"BuyerEscrowId\" IS NOT NULL");
        }
    }
}
