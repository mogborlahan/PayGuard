using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

#nullable disable

namespace PayGuard.Identity.Migrations;

/// <summary>
/// Creates identity."user_sessions" — a table the model has mapped since the
/// session-management feature (Aug 5) but which no earlier migration ever
/// created: it existed only through out-of-band history, so every fresh
/// database failed its Identity migrations ("relation identity.user_sessions
/// does not exist" cascading into admin-api boot failure).
///
/// Timestamped 2026-08-04, deliberately BEFORE
/// 20260805004336_AddActiveRoleToUserSession, which ALTERs this table —
/// EF orders migrations by their ID, so the table must exist by then.
///
/// Creates the BASE shape only (as of 2026-08-04): ActiveRole and
/// CurrentJtiLegacy are intentionally omitted — the migrations that introduce
/// them (20260805..., 20260805212357...) add their own columns and backfills.
///
/// Uses typed EF operations (CreateTable/CreateIndex) rather than raw SQL so
/// DatabaseMigrationService can verify existence and baseline this migration on
/// databases (like dev) where the table already exists out-of-band. The PK is
/// deliberately named user_sessions_pkey to match the bootstrap-created
/// constraint (EF's convention would be PK_user_sessions); the FK lives inside
/// the CreateTable op, which the reconciler does not verify by name, so the
/// bootstrap's fk_user_sessions_users_userid coexists safely.
/// </summary>
public partial class AddMissingUserSessionsTable : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "user_sessions",
            schema: "identity",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                UserId = table.Column<Guid>(type: "uuid", nullable: false),
                Status = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                DeviceLabel = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                IpAddress = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                UserAgent = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                LastActivityAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                IdleExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                AbsoluteExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                RevokedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                RevokedBy = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                RevocationReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                RefreshTokenFamilyId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                RefreshTokenVersion = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                RefreshTokenHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                CurrentJti = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                DeviceFingerprintHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
            },
            constraints: table =>
            {
                table.PrimaryKey("user_sessions_pkey", x => x.Id);
                table.ForeignKey(
                    name: "fk_user_sessions_users_userid",
                    column: x => x.UserId,
                    principalSchema: "identity",
                    principalTable: "AspNetUsers",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        // Typed index ops are baseline-verifiable; IF EXISTS guards are unnecessary
        // because CreateIndexOperation in a fresh CreateTable path cannot collide.
        migrationBuilder.CreateIndex(
            name: "IX_user_sessions_user_id_active",
            schema: "identity",
            table: "user_sessions",
            column: "UserId",
            unique: true,
            filter: "\"Status\" = 'Active'");

        migrationBuilder.CreateIndex(
            name: "IX_user_sessions_device_fingerprint",
            schema: "identity",
            table: "user_sessions",
            column: "DeviceFingerprintHash",
            unique: false,
            filter: "\"DeviceFingerprintHash\" IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_user_sessions_Status",
            schema: "identity",
            table: "user_sessions",
            column: "Status");

        migrationBuilder.CreateIndex(
            name: "IX_user_sessions_UserId",
            schema: "identity",
            table: "user_sessions",
            column: "UserId");

    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "fk_user_sessions_users_userid",
            schema: "identity",
            table: "user_sessions");

        migrationBuilder.DropTable(
            name: "user_sessions",
            schema: "identity");
    }
}
