using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PayGuard.Admin.Migrations
{
    /// <inheritdoc />
    public partial class AddApprovalRequestConfigIntent : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ConfigKey",
                schema: "admin",
                table: "approval_requests",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProposedValue",
                schema: "admin",
                table: "approval_requests",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ConfigKey",
                schema: "admin",
                table: "approval_requests");

            migrationBuilder.DropColumn(
                name: "ProposedValue",
                schema: "admin",
                table: "approval_requests");
        }
    }
}
