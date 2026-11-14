using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PayGuard.Escrow.Migrations
{
    /// <inheritdoc />
    public partial class AddFormalDeliveryTypeAndInspectionPhotos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "AfterOpeningPhotoUploadedAt",
                schema: "escrow",
                table: "delivery_records",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AfterOpeningPhotoUrl",
                schema: "escrow",
                table: "delivery_records",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "BeforeOpeningPhotoUploadedAt",
                schema: "escrow",
                table: "delivery_records",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BeforeOpeningPhotoUrl",
                schema: "escrow",
                table: "delivery_records",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FormalCourierDeliveryType",
                schema: "escrow",
                table: "delivery_records",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "InspectionNoticeAgreed",
                schema: "escrow",
                table: "delivery_records",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "InspectionNoticeAgreedAt",
                schema: "escrow",
                table: "delivery_records",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AfterOpeningPhotoUploadedAt",
                schema: "escrow",
                table: "delivery_records");

            migrationBuilder.DropColumn(
                name: "AfterOpeningPhotoUrl",
                schema: "escrow",
                table: "delivery_records");

            migrationBuilder.DropColumn(
                name: "BeforeOpeningPhotoUploadedAt",
                schema: "escrow",
                table: "delivery_records");

            migrationBuilder.DropColumn(
                name: "BeforeOpeningPhotoUrl",
                schema: "escrow",
                table: "delivery_records");

            migrationBuilder.DropColumn(
                name: "FormalCourierDeliveryType",
                schema: "escrow",
                table: "delivery_records");

            migrationBuilder.DropColumn(
                name: "InspectionNoticeAgreed",
                schema: "escrow",
                table: "delivery_records");

            migrationBuilder.DropColumn(
                name: "InspectionNoticeAgreedAt",
                schema: "escrow",
                table: "delivery_records");
        }
    }
}
