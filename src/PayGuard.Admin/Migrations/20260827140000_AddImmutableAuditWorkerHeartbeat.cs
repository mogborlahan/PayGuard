using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PayGuard.Admin.Migrations;

public partial class AddImmutableAuditWorkerHeartbeat : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "immutable_audit_worker_heartbeat",
            schema: "admin",
            columns: table => new
            {
                Id = table.Column<int>(type: "integer", nullable: false),
                LastSeenAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                ProcessedCount = table.Column<long>(type: "bigint", nullable: false),
                DeliveredCount = table.Column<long>(type: "bigint", nullable: false),
                FailedCount = table.Column<long>(type: "bigint", nullable: false),
                LastError = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true)
            },
            constraints: table => table.PrimaryKey("PK_immutable_audit_worker_heartbeat", x => x.Id));
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropTable(name: "immutable_audit_worker_heartbeat", schema: "admin");
}
