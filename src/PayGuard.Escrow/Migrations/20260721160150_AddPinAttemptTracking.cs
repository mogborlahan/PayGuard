using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PayGuard.Escrow.Migrations
{
    /// <inheritdoc />
    public partial class AddPinAttemptTracking : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "FlaggedForReview",
                schema: "escrow",
                table: "delivery_records",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "FlaggedReviewReason",
                schema: "escrow",
                table: "delivery_records",
                type: "character varying(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PinAttemptCount",
                schema: "escrow",
                table: "delivery_records",
                type: "integer",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "FlaggedForReview",
                schema: "escrow",
                table: "delivery_records");

            migrationBuilder.DropColumn(
                name: "FlaggedReviewReason",
                schema: "escrow",
                table: "delivery_records");

            migrationBuilder.DropColumn(
                name: "PinAttemptCount",
                schema: "escrow",
                table: "delivery_records");
        }
    }
}
