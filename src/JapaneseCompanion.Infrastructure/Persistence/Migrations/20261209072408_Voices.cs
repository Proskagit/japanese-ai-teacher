using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace JapaneseCompanion.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Voices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Gender",
                table: "session",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Voice",
                table: "session",
                type: "INTEGER",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Gender",
                table: "session");

            migrationBuilder.DropColumn(
                name: "Voice",
                table: "session");
        }
    }
}
