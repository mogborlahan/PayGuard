using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PayGuard.Identity.Migrations
{
    /// <inheritdoc />
    public partial class AddDelegation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "delegations",
                schema: "identity",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    DelegatorUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    DelegateUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Purpose = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Scope = table.Column<int>(type: "integer", nullable: false),
                    AllowRedelegation = table.Column<bool>(type: "boolean", nullable: false),
                    ParentDelegationId = table.Column<Guid>(type: "uuid", nullable: true),
                    AuthorizationVersion = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    RevokedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_delegations", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_delegations_DelegateUserId_Status",
                schema: "identity",
                table: "delegations",
                columns: new[] { "DelegateUserId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_delegations_DelegatorUserId_Status",
                schema: "identity",
                table: "delegations",
                columns: new[] { "DelegatorUserId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_delegations_ExpiresAt",
                schema: "identity",
                table: "delegations",
                column: "ExpiresAt");

            migrationBuilder.CreateIndex(
                name: "IX_delegations_ParentDelegationId",
                schema: "identity",
                table: "delegations",
                column: "ParentDelegationId",
                filter: "\"ParentDelegationId\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "delegations",
                schema: "identity");
        }
    }
}
