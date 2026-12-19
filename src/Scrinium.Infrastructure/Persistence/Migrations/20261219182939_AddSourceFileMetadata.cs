using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Scrinium.Infrastructure.Persistence.Migrations
{
  /// <inheritdoc />
  public partial class AddSourceFileMetadata : Migration
  {
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
      migrationBuilder.CreateTable(
          name: "SourceFileMetadata",
          columns: table => new
          {
            SourceFileId = table.Column<Guid>(type: "uuid", nullable: false),
            Ordinal = table.Column<int>(type: "integer", nullable: false),
            Key = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
            Value = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false)
          },
          constraints: table =>
          {
            table.PrimaryKey("PK_SourceFileMetadata", x => new { x.SourceFileId, x.Ordinal });
            table.ForeignKey(
                      name: "FK_SourceFileMetadata_SourceFiles_SourceFileId",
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
          name: "SourceFileMetadata");
    }
  }
}