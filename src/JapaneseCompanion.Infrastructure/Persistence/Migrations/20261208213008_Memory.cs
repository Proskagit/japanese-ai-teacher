using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace JapaneseCompanion.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Memory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "Disputed",
                table: "turn",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "HintUsed",
                table: "turn",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "Blocks",
                table: "ai_call",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "word",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Key = table.Column<string>(type: "TEXT", nullable: false),
                    Word = table.Column<string>(type: "TEXT", nullable: false),
                    Ru = table.Column<string>(type: "TEXT", nullable: false),
                    FromAi = table.Column<bool>(type: "INTEGER", nullable: false),
                    Lookups = table.Column<int>(type: "INTEGER", nullable: false),
                    AddedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LastLookupAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_word", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_word_Key",
                table: "word",
                column: "Key",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "word");

            migrationBuilder.DropColumn(
                name: "Disputed",
                table: "turn");

            migrationBuilder.DropColumn(
                name: "HintUsed",
                table: "turn");

            migrationBuilder.DropColumn(
                name: "Blocks",
                table: "ai_call");
        }
    }
}
