using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Scrinium.Infrastructure.Persistence.Migrations
{
  /// <inheritdoc />
  public partial class AddPageTexts : Migration
  {
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
      migrationBuilder.CreateTable(
          name: "PageTexts",
          columns: table => new
          {
            SourceFileId = table.Column<Guid>(type: "uuid", nullable: false),
            SourceIndex = table.Column<int>(type: "integer", nullable: false),
            Text = table.Column<string>(type: "text", nullable: false)
          },
          constraints: table =>
          {
            table.PrimaryKey("PK_PageTexts", x => new { x.SourceFileId, x.SourceIndex });
            table.ForeignKey(
                      name: "FK_PageTexts_SourceFiles_SourceFileId",
                      column: x => x.SourceFileId,
                      principalTable: "SourceFiles",
                      principalColumn: "Id",
                      onDelete: ReferentialAction.Cascade);
          });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
      migrationBuilder.DropTable(
          name: "PageTexts");
    }
  }
}