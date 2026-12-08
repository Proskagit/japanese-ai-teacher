using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace JapaneseCompanion.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Textbook : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Source",
                table: "turn",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SourcePage",
                table: "turn",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "textbook",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Title = table.Column<string>(type: "TEXT", nullable: false),
                    Path = table.Column<string>(type: "TEXT", nullable: false),
                    Hash = table.Column<string>(type: "TEXT", nullable: false),
                    Pages = table.Column<int>(type: "INTEGER", nullable: false),
                    ImportedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_textbook", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "fragment",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    TextbookId = table.Column<long>(type: "INTEGER", nullable: false),
                    Lesson = table.Column<int>(type: "INTEGER", nullable: false),
                    Section = table.Column<string>(type: "TEXT", nullable: false),
                    PdfPage = table.Column<int>(type: "INTEGER", nullable: false),
                    PrintedPage = table.Column<int>(type: "INTEGER", nullable: true),
                    Original = table.Column<string>(type: "TEXT", nullable: false),
                    Text = table.Column<string>(type: "TEXT", nullable: false),
                    Key = table.Column<string>(type: "TEXT", nullable: false),
                    X = table.Column<double>(type: "REAL", nullable: false),
                    Y = table.Column<double>(type: "REAL", nullable: false),
                    W = table.Column<double>(type: "REAL", nullable: false),
                    H = table.Column<double>(type: "REAL", nullable: false),
                    Confidence = table.Column<double>(type: "REAL", nullable: false),
                    Status = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_fragment", x => x.Id);
                    table.ForeignKey(
                        name: "FK_fragment_textbook_TextbookId",
                        column: x => x.TextbookId,
                        principalTable: "textbook",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "textbook_word",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    TextbookId = table.Column<long>(type: "INTEGER", nullable: false),
                    Kana = table.Column<string>(type: "TEXT", nullable: false),
                    Written = table.Column<string>(type: "TEXT", nullable: true),
                    Lesson = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_textbook_word", x => x.Id);
                    table.ForeignKey(
                        name: "FK_textbook_word_textbook_TextbookId",
                        column: x => x.TextbookId,
                        principalTable: "textbook",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_fragment_Lesson",
                table: "fragment",
                column: "Lesson");

            migrationBuilder.CreateIndex(
                name: "IX_fragment_TextbookId",
                table: "fragment",
                column: "TextbookId");

            migrationBuilder.CreateIndex(
                name: "IX_textbook_word_Lesson",
                table: "textbook_word",
                column: "Lesson");

            migrationBuilder.CreateIndex(
                name: "IX_textbook_word_TextbookId",
                table: "textbook_word",
                column: "TextbookId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "fragment");

            migrationBuilder.DropTable(
                name: "textbook_word");

            migrationBuilder.DropTable(
                name: "textbook");

            migrationBuilder.DropColumn(
                name: "Source",
                table: "turn");

            migrationBuilder.DropColumn(
                name: "SourcePage",
                table: "turn");
        }
    }
}
