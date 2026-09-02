using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PayGuard.Escrow.Migrations
{
    /// <inheritdoc />
    public partial class AddTransactionFeeFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "DeliveryFee",
                schema: "escrow",
                table: "transactions",
                type: "numeric(18,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "SellerFeeBps",
                schema: "escrow",
                table: "transactions",
                type: "integer",
                nullable: false,
                defaultValue: 100);

            migrationBuilder.AddColumn<decimal>(
                name: "EscrowAmount",
                schema: "escrow",
                table: "transactions",
                type: "numeric(18,2)",
                nullable: false,
                defaultValue: 0m);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DeliveryFee",
                schema: "escrow",
                table: "transactions");

            migrationBuilder.DropColumn(
                name: "SellerFeeBps",
                schema: "escrow",
                table: "transactions");

            migrationBuilder.DropColumn(
                name: "EscrowAmount",
                schema: "escrow",
                table: "transactions");
        }
    }
}
