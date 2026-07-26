using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PayGuard.Identity.Migrations
{
    /// <inheritdoc />
    public partial class AddKycOptimizationFlags : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "NinVerifiedOptimized",
                schema: "identity",
                table: "AspNetUsers",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "BvnVerifiedOptimized",
                schema: "identity",
                table: "AspNetUsers",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "NinVerifiedOptimized",
                schema: "identity",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "BvnVerifiedOptimized",
                schema: "identity",
                table: "AspNetUsers");
        }
    }
}
