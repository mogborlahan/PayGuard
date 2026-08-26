using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PayGuard.Identity.Migrations
{
    /// <inheritdoc />
    public partial class AddConsentAcceptance : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AcceptedContractVersion",
                schema: "identity",
                table: "AspNetUsers",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ContractAcceptedAtUtc",
                schema: "identity",
                table: "AspNetUsers",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "consent_acceptances",
                schema: "identity",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ContractVersion = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    AcceptedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    IpAddress = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    UserAgent = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_consent_acceptances", x => x.Id);
                    table.ForeignKey(
                        name: "FK_consent_acceptances_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalSchema: "identity",
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_consent_acceptances_AcceptedAtUtc",
                schema: "identity",
                table: "consent_acceptances",
                column: "AcceptedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_consent_acceptances_ContractVersion",
                schema: "identity",
                table: "consent_acceptances",
                column: "ContractVersion");

            migrationBuilder.CreateIndex(
                name: "IX_consent_acceptances_UserId",
                schema: "identity",
                table: "consent_acceptances",
                column: "UserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "consent_acceptances",
                schema: "identity");

            migrationBuilder.DropColumn(
                name: "AcceptedContractVersion",
                schema: "identity",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "ContractAcceptedAtUtc",
                schema: "identity",
                table: "AspNetUsers");
        }
    }
}
