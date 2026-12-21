using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Scrinium.Infrastructure.Persistence.Migrations
{
  /// <inheritdoc />
  public partial class UniqueConversionPerOriginal : Migration
  {
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
      migrationBuilder.DropIndex(
          name: "IX_SourceFiles_ConvertedFromId",
          table: "SourceFiles");

      migrationBuilder.CreateIndex(
          name: "IX_SourceFiles_ConvertedFromId",
          table: "SourceFiles",
          column: "ConvertedFromId",
          unique: true,
          filter: "\"ConvertedFromId\" IS NOT NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
      migrationBuilder.DropIndex(
          name: "IX_SourceFiles_ConvertedFromId",
          table: "SourceFiles");

      migrationBuilder.CreateIndex(
          name: "IX_SourceFiles_ConvertedFromId",
          table: "SourceFiles",
          column: "ConvertedFromId");
    }
  }
}