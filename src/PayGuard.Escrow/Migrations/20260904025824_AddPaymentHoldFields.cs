using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PayGuard.Escrow.Migrations
{
    /// <inheritdoc />
    public partial class AddPaymentHoldFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "BuyerAccountToken",
                schema: "escrow",
                table: "transactions",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PaymentProviderHoldId",
                schema: "escrow",
                table: "transactions",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SellerAccountToken",
                schema: "escrow",
                table: "transactions",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "BuyerAccountToken",
                schema: "escrow",
                table: "transactions");

            migrationBuilder.DropColumn(
                name: "PaymentProviderHoldId",
                schema: "escrow",
                table: "transactions");

            migrationBuilder.DropColumn(
                name: "SellerAccountToken",
                schema: "escrow",
                table: "transactions");
        }
    }
}
