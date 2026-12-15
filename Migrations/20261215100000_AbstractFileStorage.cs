using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FileBeam.Migrations;

public partial class AbstractFileStorage : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "ux_uploads_cloudinary_asset_id",
            table: "uploads");

        migrationBuilder.RenameColumn(
            name: "cloudinary_asset_id",
            table: "uploads",
            newName: "storage_object_id");
        migrationBuilder.RenameColumn(
            name: "cloudinary_public_id",
            table: "uploads",
            newName: "storage_key");
        migrationBuilder.RenameColumn(
            name: "secure_url",
            table: "uploads",
            newName: "url");

        migrationBuilder.AddColumn<string>(
            name: "storage_provider",
            table: "uploads",
            type: "character varying(50)",
            maxLength: 50,
            nullable: false,
            defaultValue: "cloudinary");

        migrationBuilder.CreateIndex(
            name: "ux_uploads_storage_provider_object_id",
            table: "uploads",
            columns: new[] { "storage_provider", "storage_object_id" },
            unique: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "ux_uploads_storage_provider_object_id",
            table: "uploads");

        migrationBuilder.DropColumn(
            name: "storage_provider",
            table: "uploads");

        migrationBuilder.RenameColumn(
            name: "storage_object_id",
            table: "uploads",
            newName: "cloudinary_asset_id");
        migrationBuilder.RenameColumn(
            name: "storage_key",
            table: "uploads",
            newName: "cloudinary_public_id");
        migrationBuilder.RenameColumn(
            name: "url",
            table: "uploads",
            newName: "secure_url");

        migrationBuilder.CreateIndex(
            name: "ux_uploads_cloudinary_asset_id",
            table: "uploads",
            column: "cloudinary_asset_id",
            unique: true);
    }
}
