using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace JapaneseCompanion.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Redo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "LineId",
                table: "turn",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "Retried",
                table: "turn",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "LineId",
                table: "turn");

            migrationBuilder.DropColumn(
                name: "Retried",
                table: "turn");
        }
    }
}
