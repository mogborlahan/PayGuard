using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PayGuard.KYC.Migrations
{
    /// <inheritdoc />
    public partial class AddKycExpiryAndResubmission : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "ExpiredAt",
                schema: "kyc",
                table: "kyc_documents",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ExpiresAt",
                schema: "kyc",
                table: "kyc_documents",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "PreviousVersionId",
                schema: "kyc",
                table: "kyc_documents",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_kyc_documents_ExpiresAt",
                schema: "kyc",
                table: "kyc_documents",
                column: "ExpiresAt",
                filter: "\"ExpiresAt\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_kyc_documents_PreviousVersionId",
                schema: "kyc",
                table: "kyc_documents",
                column: "PreviousVersionId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_kyc_documents_ExpiresAt",
                schema: "kyc",
                table: "kyc_documents");

            migrationBuilder.DropIndex(
                name: "IX_kyc_documents_PreviousVersionId",
                schema: "kyc",
                table: "kyc_documents");

            migrationBuilder.DropColumn(
                name: "ExpiredAt",
                schema: "kyc",
                table: "kyc_documents");

            migrationBuilder.DropColumn(
                name: "ExpiresAt",
                schema: "kyc",
                table: "kyc_documents");

            migrationBuilder.DropColumn(
                name: "PreviousVersionId",
                schema: "kyc",
                table: "kyc_documents");
        }
    }
}
