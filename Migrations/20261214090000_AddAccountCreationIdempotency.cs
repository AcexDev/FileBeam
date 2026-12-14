using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FileBeam.Migrations;

public partial class AddAccountCreationIdempotency : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "account_creation_idempotency",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                owner_account_id = table.Column<Guid>(type: "uuid", nullable: false),
                idempotency_key_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                request_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                account_id = table.Column<Guid>(type: "uuid", nullable: false),
                api_key_id = table.Column<Guid>(type: "uuid", nullable: false),
                protected_api_key = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_account_creation_idempotency", x => x.id);
                table.ForeignKey(
                    name: "FK_account_creation_idempotency_accounts_account_id",
                    column: x => x.account_id,
                    principalTable: "accounts",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_account_creation_idempotency_accounts_owner_account_id",
                    column: x => x.owner_account_id,
                    principalTable: "accounts",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_account_creation_idempotency_api_keys_api_key_id",
                    column: x => x.api_key_id,
                    principalTable: "api_keys",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_account_creation_idempotency_account_id",
            table: "account_creation_idempotency",
            column: "account_id");

        migrationBuilder.CreateIndex(
            name: "IX_account_creation_idempotency_api_key_id",
            table: "account_creation_idempotency",
            column: "api_key_id");

        migrationBuilder.CreateIndex(
            name: "ux_account_creation_idempotency_owner_key",
            table: "account_creation_idempotency",
            columns: new[] { "owner_account_id", "idempotency_key_hash" },
            unique: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "account_creation_idempotency");
    }
}
