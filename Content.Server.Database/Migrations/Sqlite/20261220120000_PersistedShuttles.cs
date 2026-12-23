using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Content.Server.Database.Migrations.Sqlite
{
    /// <inheritdoc />
    public partial class PersistedShuttles : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "persisted_shuttle",
                columns: table => new
                {
                    persisted_shuttle_id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    owner_name = table.Column<string>(type: "TEXT", nullable: false),
                    owner_user_id = table.Column<Guid>(type: "TEXT", nullable: true),
                    shuttle_name = table.Column<string>(type: "TEXT", nullable: false),
                    shuttle_name_suffix = table.Column<string>(type: "TEXT", nullable: true),
                    vessel_prototype_id = table.Column<string>(type: "TEXT", nullable: true),
                    station_name = table.Column<string>(type: "TEXT", nullable: true),
                    grid_yaml = table.Column<string>(type: "TEXT", nullable: false),
                    relative_offset_x = table.Column<double>(type: "REAL", nullable: false),
                    relative_offset_y = table.Column<double>(type: "REAL", nullable: false),
                    saved_at = table.Column<DateTime>(type: "TEXT", nullable: false),
                    size_bytes = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_persisted_shuttle", x => x.persisted_shuttle_id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_persisted_shuttle_owner_name_shuttle_name",
                table: "persisted_shuttle",
                columns: new[] { "owner_name", "shuttle_name" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "persisted_shuttle");
        }
    }
}
