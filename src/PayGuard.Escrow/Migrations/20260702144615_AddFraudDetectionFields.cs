using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PayGuard.Escrow.Migrations
{
    /// <inheritdoc />
    public partial class AddFraudDetectionFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "FraudAction",
                schema: "escrow",
                table: "transaction_events",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FraudLevel",
                schema: "escrow",
                table: "transaction_events",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "FraudScore",
                schema: "escrow",
                table: "transaction_events",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "FraudAction",
                schema: "escrow",
                table: "transaction_events");

            migrationBuilder.DropColumn(
                name: "FraudLevel",
                schema: "escrow",
                table: "transaction_events");

            migrationBuilder.DropColumn(
                name: "FraudScore",
                schema: "escrow",
                table: "transaction_events");
        }
    }
}
