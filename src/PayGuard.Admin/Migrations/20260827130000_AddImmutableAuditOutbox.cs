using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PayGuard.Admin.Migrations;

public partial class AddImmutableAuditOutbox : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "immutable_audit_outbox",
            schema: "admin",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "uuid", nullable: false),
                AuditLogId = table.Column<Guid>(type: "uuid", nullable: false),
                ActorId = table.Column<Guid>(type: "uuid", nullable: false),
                Action = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                EntityType = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                EntityId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                Details = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                AttemptCount = table.Column<int>(type: "integer", nullable: false),
                NextAttemptAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                ClaimedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                DeliveredAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                LastError = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table => table.PrimaryKey("PK_immutable_audit_outbox", x => x.Id));

        migrationBuilder.CreateIndex(
            name: "IX_immutable_audit_outbox_AuditLogId",
            schema: "admin",
            table: "immutable_audit_outbox",
            column: "AuditLogId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_immutable_audit_outbox_DeliveredAtUtc_NextAttemptAtUtc",
            schema: "admin",
            table: "immutable_audit_outbox",
            columns: new[] { "DeliveredAtUtc", "NextAttemptAtUtc" });
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropTable(name: "immutable_audit_outbox", schema: "admin");
}
