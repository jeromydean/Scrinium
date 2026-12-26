using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Scrinium.Infrastructure.Persistence.Migrations
{
  /// <inheritdoc />
  public partial class PageBarcodes : Migration
  {
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
      migrationBuilder.CreateTable(
          name: "PageBarcodes",
          columns: table => new
          {
            SourceFileId = table.Column<Guid>(type: "uuid", nullable: false),
            SourceIndex = table.Column<int>(type: "integer", nullable: false),
            Ordinal = table.Column<int>(type: "integer", nullable: false),
            Type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
            Value = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: false),
            TopLeftX = table.Column<double>(type: "double precision", nullable: false),
            TopLeftY = table.Column<double>(type: "double precision", nullable: false),
            TopRightX = table.Column<double>(type: "double precision", nullable: false),
            TopRightY = table.Column<double>(type: "double precision", nullable: false),
            BottomRightX = table.Column<double>(type: "double precision", nullable: false),
            BottomRightY = table.Column<double>(type: "double precision", nullable: false),
            BottomLeftX = table.Column<double>(type: "double precision", nullable: false),
            BottomLeftY = table.Column<double>(type: "double precision", nullable: false)
          },
          constraints: table =>
          {
            table.PrimaryKey("PK_PageBarcodes", x => new { x.SourceFileId, x.SourceIndex, x.Ordinal });
            table.ForeignKey(
                      name: "FK_PageBarcodes_SourceFiles_SourceFileId",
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
          name: "PageBarcodes");
    }
  }
}