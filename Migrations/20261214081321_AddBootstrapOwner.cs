using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FileBeam.Migrations
{
    /// <inheritdoc />
    public partial class AddBootstrapOwner : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "is_bootstrap_owner",
                table: "accounts",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            // Preserve the bootstrap account as the owner on existing installations.
            migrationBuilder.Sql(
                "UPDATE accounts SET is_bootstrap_owner = TRUE " +
                "WHERE id = (SELECT id FROM accounts ORDER BY created_at, id LIMIT 1)");

            migrationBuilder.CreateIndex(
                name: "ux_accounts_single_bootstrap_owner",
                table: "accounts",
                column: "is_bootstrap_owner",
                unique: true,
                filter: "\"is_bootstrap_owner\" = TRUE");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_accounts_single_bootstrap_owner",
                table: "accounts");

            migrationBuilder.DropColumn(
                name: "is_bootstrap_owner",
                table: "accounts");
        }
    }
}
