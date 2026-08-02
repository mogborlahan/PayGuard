using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PayGuard.Payments.Migrations
{
    /// <inheritdoc />
    public partial class AddPaymentLinkFeeBps : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "BuyerFeeBps",
                schema: "payments",
                table: "payment_links",
                type: "integer",
                nullable: false,
                defaultValue: 100);

            migrationBuilder.AddColumn<int>(
                name: "SellerFeeBps",
                schema: "payments",
                table: "payment_links",
                type: "integer",
                nullable: false,
                defaultValue: 100);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "BuyerFeeBps",
                schema: "payments",
                table: "payment_links");

            migrationBuilder.DropColumn(
                name: "SellerFeeBps",
                schema: "payments",
                table: "payment_links");
        }
    }
}
