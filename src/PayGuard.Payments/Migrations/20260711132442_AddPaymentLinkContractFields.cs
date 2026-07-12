using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PayGuard.Payments.Migrations
{
    /// <inheritdoc />
    public partial class AddPaymentLinkContractFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Category",
                schema: "payments",
                table: "payment_links",
                type: "character varying(50)",
                maxLength: 50,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "DetailedDescription",
                schema: "payments",
                table: "payment_links",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "InspectionWindowHours",
                schema: "payments",
                table: "payment_links",
                type: "integer",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Category",
                schema: "payments",
                table: "payment_links");

            migrationBuilder.DropColumn(
                name: "DetailedDescription",
                schema: "payments",
                table: "payment_links");

            migrationBuilder.DropColumn(
                name: "InspectionWindowHours",
                schema: "payments",
                table: "payment_links");
        }
    }
}
