using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PayGuard.Dispute.Migrations
{
    /// <inheritdoc />
    public partial class AddDisputeResolutionProposals : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "dispute_resolution_proposals",
                schema: "dispute",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    DisputeId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProposedByAdminId = table.Column<Guid>(type: "uuid", nullable: false),
                    BuyerBps = table.Column<int>(type: "integer", nullable: false),
                    SellerBps = table.Column<int>(type: "integer", nullable: false),
                    Severity = table.Column<int>(type: "integer", nullable: false),
                    FaultParty = table.Column<int>(type: "integer", nullable: false),
                    Notes = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    EvidenceMerkleRootAtProposal = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    Executed = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_dispute_resolution_proposals", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "dispute_resolution_approvals",
                schema: "dispute",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProposalId = table.Column<Guid>(type: "uuid", nullable: false),
                    AdminId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_dispute_resolution_approvals", x => x.Id);
                    table.ForeignKey(
                        name: "FK_dispute_resolution_approvals_dispute_resolution_proposals_P~",
                        column: x => x.ProposalId,
                        principalSchema: "dispute",
                        principalTable: "dispute_resolution_proposals",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_dispute_resolution_approvals_AdminId",
                schema: "dispute",
                table: "dispute_resolution_approvals",
                column: "AdminId");

            migrationBuilder.CreateIndex(
                name: "IX_dispute_resolution_approvals_ProposalId_AdminId",
                schema: "dispute",
                table: "dispute_resolution_approvals",
                columns: new[] { "ProposalId", "AdminId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_dispute_resolution_proposals_DisputeId",
                schema: "dispute",
                table: "dispute_resolution_proposals",
                column: "DisputeId");

            migrationBuilder.CreateIndex(
                name: "IX_dispute_resolution_proposals_ProposedByAdminId",
                schema: "dispute",
                table: "dispute_resolution_proposals",
                column: "ProposedByAdminId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "dispute_resolution_approvals",
                schema: "dispute");

            migrationBuilder.DropTable(
                name: "dispute_resolution_proposals",
                schema: "dispute");
        }
    }
}
