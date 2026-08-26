using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PayGuard.Identity.Migrations
{
    /// <inheritdoc />
    public partial class AddActiveRoleToUserSession : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ActiveRole",
                schema: "identity",
                table: "user_sessions",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ActiveRole",
                schema: "identity",
                table: "user_sessions");
        }
    }
}
