using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PayGuard.Admin.Migrations
{
    /// <inheritdoc />
    public partial class AddConfigGovernance : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "Value",
                schema: "admin",
                table: "system_configurations",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500);

            migrationBuilder.AddColumn<int>(
                name: "Category",
                schema: "admin",
                table: "system_configurations",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<bool>(
                name: "IsSecret",
                schema: "admin",
                table: "system_configurations",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "Tier",
                schema: "admin",
                table: "system_configurations",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<int>(
                name: "ValueType",
                schema: "admin",
                table: "system_configurations",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "Version",
                schema: "admin",
                table: "system_configurations",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.CreateTable(
                name: "approval_requests",
                schema: "admin",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    RequestType = table.Column<int>(type: "integer", nullable: false),
                    TransactionId = table.Column<Guid>(type: "uuid", nullable: true),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    RequestedBy = table.Column<Guid>(type: "uuid", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    ReviewedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    ReviewedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    RejectionReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_approval_requests", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "system_configuration_history",
                schema: "admin",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Key = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    OldValueMasked = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    NewValueMasked = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    ChangedBy = table.Column<Guid>(type: "uuid", nullable: false),
                    ChangedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    Action = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    NewVersion = table.Column<int>(type: "integer", nullable: false),
                    ApprovalStatus = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                    ApprovedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    ApprovedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_system_configuration_history", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_system_configurations_Category",
                schema: "admin",
                table: "system_configurations",
                column: "Category");

            migrationBuilder.CreateIndex(
                name: "IX_system_configurations_Tier",
                schema: "admin",
                table: "system_configurations",
                column: "Tier");

            migrationBuilder.CreateIndex(
                name: "IX_approval_requests_RequestedBy",
                schema: "admin",
                table: "approval_requests",
                column: "RequestedBy");

            migrationBuilder.CreateIndex(
                name: "IX_approval_requests_Status",
                schema: "admin",
                table: "approval_requests",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_approval_requests_TransactionId",
                schema: "admin",
                table: "approval_requests",
                column: "TransactionId");

            migrationBuilder.CreateIndex(
                name: "IX_system_configuration_history_ApprovalStatus",
                schema: "admin",
                table: "system_configuration_history",
                column: "ApprovalStatus");

            migrationBuilder.CreateIndex(
                name: "IX_system_configuration_history_ChangedAt",
                schema: "admin",
                table: "system_configuration_history",
                column: "ChangedAt");

            migrationBuilder.CreateIndex(
                name: "IX_system_configuration_history_Key",
                schema: "admin",
                table: "system_configuration_history",
                column: "Key");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "approval_requests",
                schema: "admin");

            migrationBuilder.DropTable(
                name: "system_configuration_history",
                schema: "admin");

            migrationBuilder.DropIndex(
                name: "IX_system_configurations_Category",
                schema: "admin",
                table: "system_configurations");

            migrationBuilder.DropIndex(
                name: "IX_system_configurations_Tier",
                schema: "admin",
                table: "system_configurations");

            migrationBuilder.DropColumn(
                name: "Category",
                schema: "admin",
                table: "system_configurations");

            migrationBuilder.DropColumn(
                name: "IsSecret",
                schema: "admin",
                table: "system_configurations");

            migrationBuilder.DropColumn(
                name: "Tier",
                schema: "admin",
                table: "system_configurations");

            migrationBuilder.DropColumn(
                name: "ValueType",
                schema: "admin",
                table: "system_configurations");

            migrationBuilder.DropColumn(
                name: "Version",
                schema: "admin",
                table: "system_configurations");

            migrationBuilder.AlterColumn<string>(
                name: "Value",
                schema: "admin",
                table: "system_configurations",
                type: "character varying(500)",
                maxLength: 500,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(2000)",
                oldMaxLength: 2000);
        }
    }
}
