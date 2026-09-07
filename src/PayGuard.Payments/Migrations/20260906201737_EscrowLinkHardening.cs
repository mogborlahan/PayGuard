using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PayGuard.Payments.Migrations
{
    /// <inheritdoc />
    /// <summary>
    /// Escrow-link hardening (EscrowID_Hardening spec §5/§6/§7):
    ///  - LinkType: explicit DIRECTED(0)/OPEN(1) classification — legacy links are
    ///    audited and classified from their binding: links with a locked buyer at
    ///    creation are DIRECTED, links created without a buyer lock were effectively
    ///    first-claimant and become OPEN (spec §38.7 — never silently default all to
    ///    one type).
    ///  - TokenHash: SHA-256 (lowercase hex) of the redemption credential, backfilled
    ///    for every existing row BEFORE the unique index is created, enabling
    ///    constant-time hash lookup (spec §6.2).
    ///  - AuthorizationVersion: creator's credentialVersion at creation (defaults to
    ///    1 for legacy links; rotation invalidates stale outstanding links, §7.2).
    /// </summary>
    public partial class EscrowLinkHardening : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "AuthorizationVersion",
                schema: "payments",
                table: "payment_links",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<int>(
                name: "LinkType",
                schema: "payments",
                table: "payment_links",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "TokenHash",
                schema: "payments",
                table: "payment_links",
                type: "character varying(64)",
                maxLength: 64,
                nullable: false,
                defaultValue: "");

            // Backfill the hashed credential (lowercase hex SHA-256, matching
            // PaymentLink.ComputeTokenHash) before the unique index is created.
            // sha256() is a built-in PostgreSQL function (no pgcrypto needed).
            migrationBuilder.Sql(@"
                UPDATE payments.payment_links
                SET ""TokenHash"" = encode(sha256(convert_to(""Token"", 'UTF8')), 'hex')
                WHERE ""TokenHash"" = ''");

            // Explicit legacy classification (spec §38.7): links bound to a buyer at
            // creation are DIRECTED; unlockable links behaved as first-claimant (OPEN).
            migrationBuilder.Sql(@"
                UPDATE payments.payment_links
                SET ""LinkType"" = 1
                WHERE ""LinkType"" = 0 AND ""LockedBuyerId"" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_payment_links_AuthorizationVersion",
                schema: "payments",
                table: "payment_links",
                column: "AuthorizationVersion");

            migrationBuilder.CreateIndex(
                name: "IX_payment_links_LinkType",
                schema: "payments",
                table: "payment_links",
                column: "LinkType");

            migrationBuilder.CreateIndex(
                name: "IX_payment_links_TokenHash",
                schema: "payments",
                table: "payment_links",
                column: "TokenHash",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_payment_links_AuthorizationVersion",
                schema: "payments",
                table: "payment_links");

            migrationBuilder.DropIndex(
                name: "IX_payment_links_LinkType",
                schema: "payments",
                table: "payment_links");

            migrationBuilder.DropIndex(
                name: "IX_payment_links_TokenHash",
                schema: "payments",
                table: "payment_links");

            migrationBuilder.DropColumn(
                name: "AuthorizationVersion",
                schema: "payments",
                table: "payment_links");

            migrationBuilder.DropColumn(
                name: "LinkType",
                schema: "payments",
                table: "payment_links");

            migrationBuilder.DropColumn(
                name: "TokenHash",
                schema: "payments",
                table: "payment_links");
        }
    }
}
