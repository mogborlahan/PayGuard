using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PayGuard.Escrow.Migrations
{
    /// <inheritdoc />
    public partial class WidenDeliverySplitCodes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "BuyerPin",
                schema: "escrow",
                table: "delivery_records",
                type: "character varying(6)",
                maxLength: 6,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DeliveryAttemptCount",
                schema: "escrow",
                table: "delivery_records",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "DeliveryCallRecordingUrl",
                schema: "escrow",
                table: "delivery_records",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DeliveryCallSid",
                schema: "escrow",
                table: "delivery_records",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DispatchAttemptCount",
                schema: "escrow",
                table: "delivery_records",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "DispatchCallRecordingUrl",
                schema: "escrow",
                table: "delivery_records",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DispatchCallSid",
                schema: "escrow",
                table: "delivery_records",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "DispatchConfirmedAt",
                schema: "escrow",
                table: "delivery_records",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FullCodeHash",
                schema: "escrow",
                table: "delivery_records",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "LockedReason",
                schema: "escrow",
                table: "delivery_records",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ReissueCount",
                schema: "escrow",
                table: "delivery_records",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<Guid>(
                name: "ReissuedFromId",
                schema: "escrow",
                table: "delivery_records",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SellerPin",
                schema: "escrow",
                table: "delivery_records",
                type: "character varying(6)",
                maxLength: 6,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ivr_call_logs",
                schema: "escrow",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    DeliveryRecordId = table.Column<Guid>(type: "uuid", nullable: false),
                    Leg = table.Column<int>(type: "integer", nullable: false),
                    Direction = table.Column<int>(type: "integer", nullable: false),
                    FromNumber = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    ToNumber = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    DtmfEnteredHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    Result = table.Column<int>(type: "integer", nullable: false),
                    CallDurationMs = table.Column<int>(type: "integer", nullable: false),
                    ProviderCallSid = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    RecordingUrl = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    DisclosurePlayed = table.Column<bool>(type: "boolean", nullable: false),
                    Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ivr_call_logs", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ivr_rate_limit_counters",
                schema: "escrow",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    WindowStart = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    WindowType = table.Column<int>(type: "integer", nullable: false),
                    CallCount = table.Column<int>(type: "integer", nullable: false),
                    MismatchCount = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ivr_rate_limit_counters", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "rule_definitions",
                schema: "escrow",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Label = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    FromStatusCode = table.Column<int>(type: "integer", nullable: false),
                    TransitionName = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    ToStatusCode = table.Column<int>(type: "integer", nullable: false),
                    IsEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    IsOverride = table.Column<bool>(type: "boolean", nullable: false),
                    Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    UpdatedBy = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_rule_definitions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "split_instructions",
                schema: "escrow",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TransactionId = table.Column<Guid>(type: "uuid", nullable: false),
                    BeneficiaryId = table.Column<Guid>(type: "uuid", nullable: false),
                    Percentage = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    Label = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Status = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ProcessedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_split_instructions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_split_instructions_transactions_TransactionId",
                        column: x => x.TransactionId,
                        principalSchema: "escrow",
                        principalTable: "transactions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "telephony_cost_logs",
                schema: "escrow",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    DeliveryRecordId = table.Column<Guid>(type: "uuid", nullable: false),
                    CallSid = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Provider = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    Leg = table.Column<int>(type: "integer", nullable: false),
                    CallDurationMs = table.Column<int>(type: "integer", nullable: false),
                    EstimatedCost = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    ActualCost = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: true),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    RatePerMinute = table.Column<decimal>(type: "numeric(18,4)", precision: 18, scale: 4, nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_telephony_cost_logs", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_delivery_records_DeliveryCallSid",
                schema: "escrow",
                table: "delivery_records",
                column: "DeliveryCallSid");

            migrationBuilder.CreateIndex(
                name: "IX_delivery_records_DispatchCallSid",
                schema: "escrow",
                table: "delivery_records",
                column: "DispatchCallSid");

            migrationBuilder.CreateIndex(
                name: "IX_ivr_call_logs_CreatedAt",
                schema: "escrow",
                table: "ivr_call_logs",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_ivr_call_logs_DeliveryRecordId",
                schema: "escrow",
                table: "ivr_call_logs",
                column: "DeliveryRecordId");

            migrationBuilder.CreateIndex(
                name: "IX_ivr_call_logs_ProviderCallSid",
                schema: "escrow",
                table: "ivr_call_logs",
                column: "ProviderCallSid");

            migrationBuilder.CreateIndex(
                name: "IX_ivr_rate_limit_counters_WindowStart_WindowType",
                schema: "escrow",
                table: "ivr_rate_limit_counters",
                columns: new[] { "WindowStart", "WindowType" });

            migrationBuilder.CreateIndex(
                name: "IX_rule_definitions_FromStatusCode_TransitionName",
                schema: "escrow",
                table: "rule_definitions",
                columns: new[] { "FromStatusCode", "TransitionName" },
                filter: "\"IsEnabled\" = true");

            migrationBuilder.CreateIndex(
                name: "IX_split_instructions_Status",
                schema: "escrow",
                table: "split_instructions",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_split_instructions_TransactionId",
                schema: "escrow",
                table: "split_instructions",
                column: "TransactionId");

            migrationBuilder.CreateIndex(
                name: "IX_telephony_cost_logs_CallSid",
                schema: "escrow",
                table: "telephony_cost_logs",
                column: "CallSid");

            migrationBuilder.CreateIndex(
                name: "IX_telephony_cost_logs_CreatedAt",
                schema: "escrow",
                table: "telephony_cost_logs",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_telephony_cost_logs_DeliveryRecordId",
                schema: "escrow",
                table: "telephony_cost_logs",
                column: "DeliveryRecordId");

            migrationBuilder.CreateIndex(
                name: "IX_telephony_cost_logs_Provider",
                schema: "escrow",
                table: "telephony_cost_logs",
                column: "Provider");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ivr_call_logs",
                schema: "escrow");

            migrationBuilder.DropTable(
                name: "ivr_rate_limit_counters",
                schema: "escrow");

            migrationBuilder.DropTable(
                name: "rule_definitions",
                schema: "escrow");

            migrationBuilder.DropTable(
                name: "split_instructions",
                schema: "escrow");

            migrationBuilder.DropTable(
                name: "telephony_cost_logs",
                schema: "escrow");

            migrationBuilder.DropIndex(
                name: "IX_delivery_records_DeliveryCallSid",
                schema: "escrow",
                table: "delivery_records");

            migrationBuilder.DropIndex(
                name: "IX_delivery_records_DispatchCallSid",
                schema: "escrow",
                table: "delivery_records");

            migrationBuilder.DropColumn(
                name: "BuyerPin",
                schema: "escrow",
                table: "delivery_records");

            migrationBuilder.DropColumn(
                name: "DeliveryAttemptCount",
                schema: "escrow",
                table: "delivery_records");

            migrationBuilder.DropColumn(
                name: "DeliveryCallRecordingUrl",
                schema: "escrow",
                table: "delivery_records");

            migrationBuilder.DropColumn(
                name: "DeliveryCallSid",
                schema: "escrow",
                table: "delivery_records");

            migrationBuilder.DropColumn(
                name: "DispatchAttemptCount",
                schema: "escrow",
                table: "delivery_records");

            migrationBuilder.DropColumn(
                name: "DispatchCallRecordingUrl",
                schema: "escrow",
                table: "delivery_records");

            migrationBuilder.DropColumn(
                name: "DispatchCallSid",
                schema: "escrow",
                table: "delivery_records");

            migrationBuilder.DropColumn(
                name: "DispatchConfirmedAt",
                schema: "escrow",
                table: "delivery_records");

            migrationBuilder.DropColumn(
                name: "FullCodeHash",
                schema: "escrow",
                table: "delivery_records");

            migrationBuilder.DropColumn(
                name: "LockedReason",
                schema: "escrow",
                table: "delivery_records");

            migrationBuilder.DropColumn(
                name: "ReissueCount",
                schema: "escrow",
                table: "delivery_records");

            migrationBuilder.DropColumn(
                name: "ReissuedFromId",
                schema: "escrow",
                table: "delivery_records");

            migrationBuilder.DropColumn(
                name: "SellerPin",
                schema: "escrow",
                table: "delivery_records");
        }
    }
}
