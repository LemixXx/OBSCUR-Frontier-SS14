using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Content.Server.Database.Migrations.Sqlite
{
    /// <inheritdoc />
    public partial class BankStorageItems : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "bank_storage_item",
                columns: table => new
                {
                    bank_storage_item_id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    user_id = table.Column<Guid>(type: "TEXT", nullable: false),
                    cell_index = table.Column<int>(type: "INTEGER", nullable: false),
                    item_yaml = table.Column<string>(type: "TEXT", nullable: false),
                    item_name = table.Column<string>(type: "TEXT", nullable: true),
                    prototype_id = table.Column<string>(type: "TEXT", nullable: true),
                    updated_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    size_bytes = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_bank_storage_item", x => x.bank_storage_item_id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_bank_storage_item_user_id_cell_index",
                table: "bank_storage_item",
                columns: new[] { "user_id", "cell_index" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "bank_storage_item");
        }
    }
}
