using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PayGuard.Admin.Migrations
{
    /// <inheritdoc />
    public partial class AddAuditOnBehalfOfSubject : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "OnBehalfOfUserId",
                schema: "admin",
                table: "audit_logs",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_audit_logs_OnBehalfOfUserId",
                schema: "admin",
                table: "audit_logs",
                column: "OnBehalfOfUserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_audit_logs_OnBehalfOfUserId",
                schema: "admin",
                table: "audit_logs");

            migrationBuilder.DropColumn(
                name: "OnBehalfOfUserId",
                schema: "admin",
                table: "audit_logs");
        }
    }
}
