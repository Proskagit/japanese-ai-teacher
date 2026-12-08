using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace JapaneseCompanion.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Course : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Step",
                table: "turn",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Task",
                table: "turn",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Plan",
                table: "session",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "review_card",
                columns: table => new
                {
                    Key = table.Column<string>(type: "TEXT", nullable: false),
                    Word = table.Column<string>(type: "TEXT", nullable: false),
                    Ru = table.Column<string>(type: "TEXT", nullable: false),
                    Stability = table.Column<double>(type: "REAL", nullable: false),
                    Difficulty = table.Column<double>(type: "REAL", nullable: false),
                    Due = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LastAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    Reps = table.Column<int>(type: "INTEGER", nullable: false),
                    Lapses = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_review_card", x => x.Key);
                });

            migrationBuilder.CreateIndex(
                name: "IX_review_card_Due",
                table: "review_card",
                column: "Due");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "review_card");

            migrationBuilder.DropColumn(
                name: "Step",
                table: "turn");

            migrationBuilder.DropColumn(
                name: "Task",
                table: "turn");

            migrationBuilder.DropColumn(
                name: "Plan",
                table: "session");
        }
    }
}
