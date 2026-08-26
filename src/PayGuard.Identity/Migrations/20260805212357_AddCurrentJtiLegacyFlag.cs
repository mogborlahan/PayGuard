using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PayGuard.Identity.Migrations
{
    /// <inheritdoc />
    public partial class AddCurrentJtiLegacyFlag : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "CurrentJtiLegacy",
                schema: "identity",
                table: "user_sessions",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            // Backfill (runs once, at deploy): every ACTIVE session that exists when
            // this migration applies was created by pre-jti-fix code — its CurrentJti
            // is either NULL/empty (broken) or a random GUID in the SAME format as a
            // real jti (both are Guid.NewGuid().ToString("N")), so it cannot be told
            // apart in SQL. Cross-referencing refresh_token_usage_log (its Jti column
            // mirrors session.CurrentJti — it never holds the live token's jti) or
            // session_event_logs (no jti payload) yields no discriminator either; the
            // fix has no timestamp marker in the data. Flag them all — the per-request
            // session check SELF-HEALS false positives (a successful check with the
            // token's real jti clears the flag), and token refresh clears it whenever
            // a real jti is stored. In a clean deploy (fix + migration shipped
            // together) every flagged session genuinely forces a re-login.
            migrationBuilder.Sql(
                "UPDATE identity.\"user_sessions\" SET \"CurrentJtiLegacy\" = true " +
                "WHERE \"Status\" = 'Active';");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CurrentJtiLegacy",
                schema: "identity",
                table: "user_sessions");
        }
    }
}
