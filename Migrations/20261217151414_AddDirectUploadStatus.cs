using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FileBeam.Migrations
{
    /// <inheritdoc />
    public partial class AddDirectUploadStatus : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "direct_upload_expires_at",
                table: "uploads",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "status",
                table: "uploads",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "ready");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "direct_upload_expires_at",
                table: "uploads");

            migrationBuilder.DropColumn(
                name: "status",
                table: "uploads");
        }
    }
}
