using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PayGuard.Identity.Migrations
{
    /// <inheritdoc />
    public partial class HmacNinHashing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The raw/encrypted NIN column is removed: duplicate detection now uses
            // the keyed HMAC in NinHash only.
            migrationBuilder.DropColumn(
                name: "NinNumber",
                schema: "identity",
                table: "AspNetUsers");

            migrationBuilder.AlterColumn<string>(
                name: "NinHash",
                schema: "identity",
                table: "AspNetUsers",
                type: "character varying(64)",
                maxLength: 64,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "text",
                oldNullable: true);

            // Legacy values were plain SHA-256. They cannot be converted to the new
            // keyed HMAC without the original NIN, so clear them instead of retaining
            // an offline-enumerable hash.
            migrationBuilder.Sql(
                "UPDATE identity.\"AspNetUsers\" SET \"NinHash\" = NULL WHERE \"NinHash\" IS NOT NULL;");

            migrationBuilder.CreateIndex(
                name: "IX_AspNetUsers_NinHash",
                schema: "identity",
                table: "AspNetUsers",
                column: "NinHash",
                unique: true,
                filter: "\"NinHash\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_AspNetUsers_NinHash",
                schema: "identity",
                table: "AspNetUsers");

            migrationBuilder.AlterColumn<string>(
                name: "NinHash",
                schema: "identity",
                table: "AspNetUsers",
                type: "text",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(64)",
                oldMaxLength: 64,
                oldNullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NinNumber",
                schema: "identity",
                table: "AspNetUsers",
                type: "text",
                nullable: true);
        }
    }
}
