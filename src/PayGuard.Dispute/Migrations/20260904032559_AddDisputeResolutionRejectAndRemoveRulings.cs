using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PayGuard.Dispute.Migrations
{
    /// <inheritdoc />
    public partial class AddDisputeResolutionRejectAndRemoveRulings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "dispute_rulings",
                schema: "dispute");

            migrationBuilder.AddColumn<bool>(
                name: "Rejected",
                schema: "dispute",
                table: "dispute_resolution_proposals",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "RejectedAt",
                schema: "dispute",
                table: "dispute_resolution_proposals",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Rejected",
                schema: "dispute",
                table: "dispute_resolution_proposals");

            migrationBuilder.DropColumn(
                name: "RejectedAt",
                schema: "dispute",
                table: "dispute_resolution_proposals");

            migrationBuilder.CreateTable(
                name: "dispute_rulings",
                schema: "dispute",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AdminNotes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    BuyerBps = table.Column<int>(type: "integer", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    DecidedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    DecidedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    DisputeId = table.Column<Guid>(type: "uuid", nullable: false),
                    FaultParty = table.Column<int>(type: "integer", nullable: false),
                    ProposedBy = table.Column<Guid>(type: "uuid", nullable: false),
                    Resolution = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    ResolutionType = table.Column<int>(type: "integer", nullable: false),
                    RubricJson = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    SellerBps = table.Column<int>(type: "integer", nullable: true),
                    Severity = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_dispute_rulings", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_dispute_rulings_DisputeId_Status",
                schema: "dispute",
                table: "dispute_rulings",
                columns: new[] { "DisputeId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_dispute_rulings_ProposedBy",
                schema: "dispute",
                table: "dispute_rulings",
                column: "ProposedBy");
        }
    }
}
