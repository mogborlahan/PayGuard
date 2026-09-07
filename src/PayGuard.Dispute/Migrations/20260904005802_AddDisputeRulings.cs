using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PayGuard.Dispute.Migrations
{
    /// <inheritdoc />
    public partial class AddDisputeRulings : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "dispute_rulings",
                schema: "dispute",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    DisputeId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProposedBy = table.Column<Guid>(type: "uuid", nullable: false),
                    ResolutionType = table.Column<int>(type: "integer", nullable: false),
                    BuyerBps = table.Column<int>(type: "integer", nullable: true),
                    SellerBps = table.Column<int>(type: "integer", nullable: true),
                    Resolution = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    Severity = table.Column<int>(type: "integer", nullable: false),
                    FaultParty = table.Column<int>(type: "integer", nullable: false),
                    RubricJson = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    AdminNotes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    DecidedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    DecidedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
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

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "dispute_rulings",
                schema: "dispute");
        }
    }
}
