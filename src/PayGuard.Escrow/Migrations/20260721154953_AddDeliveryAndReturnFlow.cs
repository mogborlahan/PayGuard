using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PayGuard.Escrow.Migrations
{
    /// <inheritdoc />
    public partial class AddDeliveryAndReturnFlow : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "LockedBuyerAccountId",
                schema: "escrow",
                table: "transactions",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "buyer_reassignments",
                schema: "escrow",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TransactionId = table.Column<Guid>(type: "uuid", nullable: false),
                    OldBuyerAccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    NewBuyerAccountId = table.Column<Guid>(type: "uuid", nullable: false),
                    ActorId = table.Column<Guid>(type: "uuid", nullable: false),
                    Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_buyer_reassignments", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "delivery_records",
                schema: "escrow",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TransactionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    DispatchType = table.Column<int>(type: "integer", nullable: false),
                    RiderOrBusName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    RiderOrBusPhone = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    PickupStationName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    PickupStationAddress = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    FormalCourierName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    FormalCourierTrackingCode = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    DeliveryPin = table.Column<string>(type: "character varying(6)", maxLength: 6, nullable: false),
                    HandoffPhotoUrl = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    HandoffPhotoTakenAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    DispatchedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ConfirmedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    StillWaitingPings = table.Column<string>(type: "text", nullable: false),
                    InformalAcknowledged = table.Column<bool>(type: "boolean", nullable: false),
                    InformalAcknowledgedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    TransactionAmount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_delivery_records", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "link_access_attempts",
                schema: "escrow",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TokenHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    TransactionId = table.Column<Guid>(type: "uuid", nullable: true),
                    AttemptedAccountId = table.Column<Guid>(type: "uuid", nullable: true),
                    Result = table.Column<int>(type: "integer", nullable: false),
                    IpAddress = table.Column<string>(type: "character varying(45)", maxLength: 45, nullable: true),
                    UserAgent = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_link_access_attempts", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "return_records",
                schema: "escrow",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TransactionId = table.Column<Guid>(type: "uuid", nullable: false),
                    DisputeId = table.Column<Guid>(type: "uuid", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    FaultParty = table.Column<int>(type: "integer", nullable: false),
                    CostResponsibility = table.Column<int>(type: "integer", nullable: false),
                    ReturnDeadline = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    RiderOrBusName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    RiderOrBusPhone = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    PickupStationName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    ReturnPin = table.Column<string>(type: "character varying(6)", maxLength: 6, nullable: false),
                    HandoffPhotoUrl = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    HandoffPhotoTakenAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    DispatchedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ConfirmedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    SellerDisputedCondition = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_return_records", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "rider_reputation",
                schema: "escrow",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PhoneNumber = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    TotalDeliveriesCount = table.Column<int>(type: "integer", nullable: false),
                    DisputedDeliveriesCount = table.Column<int>(type: "integer", nullable: false),
                    LastUsedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    FirstSeenAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_rider_reputation", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_buyer_reassignments_CreatedAt",
                schema: "escrow",
                table: "buyer_reassignments",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_buyer_reassignments_TransactionId",
                schema: "escrow",
                table: "buyer_reassignments",
                column: "TransactionId");

            migrationBuilder.CreateIndex(
                name: "IX_delivery_records_RiderOrBusPhone",
                schema: "escrow",
                table: "delivery_records",
                column: "RiderOrBusPhone");

            migrationBuilder.CreateIndex(
                name: "IX_delivery_records_TransactionId",
                schema: "escrow",
                table: "delivery_records",
                column: "TransactionId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_link_access_attempts_AttemptedAccountId",
                schema: "escrow",
                table: "link_access_attempts",
                column: "AttemptedAccountId");

            migrationBuilder.CreateIndex(
                name: "IX_link_access_attempts_CreatedAt",
                schema: "escrow",
                table: "link_access_attempts",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_link_access_attempts_TokenHash",
                schema: "escrow",
                table: "link_access_attempts",
                column: "TokenHash");

            migrationBuilder.CreateIndex(
                name: "IX_link_access_attempts_TransactionId",
                schema: "escrow",
                table: "link_access_attempts",
                column: "TransactionId");

            migrationBuilder.CreateIndex(
                name: "IX_return_records_DisputeId",
                schema: "escrow",
                table: "return_records",
                column: "DisputeId");

            migrationBuilder.CreateIndex(
                name: "IX_return_records_TransactionId",
                schema: "escrow",
                table: "return_records",
                column: "TransactionId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_rider_reputation_PhoneNumber",
                schema: "escrow",
                table: "rider_reputation",
                column: "PhoneNumber",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "buyer_reassignments",
                schema: "escrow");

            migrationBuilder.DropTable(
                name: "delivery_records",
                schema: "escrow");

            migrationBuilder.DropTable(
                name: "link_access_attempts",
                schema: "escrow");

            migrationBuilder.DropTable(
                name: "return_records",
                schema: "escrow");

            migrationBuilder.DropTable(
                name: "rider_reputation",
                schema: "escrow");

            migrationBuilder.DropColumn(
                name: "LockedBuyerAccountId",
                schema: "escrow",
                table: "transactions");
        }
    }
}
