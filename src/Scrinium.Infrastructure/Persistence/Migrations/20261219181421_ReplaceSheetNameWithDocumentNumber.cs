using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Scrinium.Infrastructure.Persistence.Migrations
{
  /// <summary>
  /// Removes bundle names, gives every bundle (root sheet) a document number from the
  /// <c>DocumentNumbers</c> sequence, and adds per-sheet upload facts (empty for existing rows).
  /// </summary>
  public partial class ReplaceSheetNameWithDocumentNumber : Migration
  {
    // Numbers every existing root once, in no particular order. Children keep NULL.
    private const string BackfillDocumentNumbersSql = """
      UPDATE "Sheets" SET "DocumentNumber" = nextval('"DocumentNumbers"') WHERE "ParentSheetId" IS NULL;
      """;

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
      migrationBuilder.DropColumn(
          name: "Name",
          table: "Sheets");

      migrationBuilder.CreateSequence(
          name: "DocumentNumbers");

      migrationBuilder.AddColumn<long>(
          name: "DocumentNumber",
          table: "Sheets",
          type: "bigint",
          nullable: true);

      migrationBuilder.AddColumn<DateTimeOffset>(
          name: "UploadedAt",
          table: "Sheets",
          type: "timestamp with time zone",
          nullable: true);

      migrationBuilder.AddColumn<string>(
          name: "UploadedBy",
          table: "Sheets",
          type: "character varying(255)",
          maxLength: 255,
          nullable: true);

      migrationBuilder.Sql(BackfillDocumentNumbersSql);

      migrationBuilder.CreateIndex(
          name: "IX_Sheets_DocumentNumber",
          table: "Sheets",
          column: "DocumentNumber",
          unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
      migrationBuilder.DropIndex(
          name: "IX_Sheets_DocumentNumber",
          table: "Sheets");

      migrationBuilder.DropColumn(
          name: "DocumentNumber",
          table: "Sheets");

      migrationBuilder.DropColumn(
          name: "UploadedAt",
          table: "Sheets");

      migrationBuilder.DropColumn(
          name: "UploadedBy",
          table: "Sheets");

      migrationBuilder.DropSequence(
          name: "DocumentNumbers");

      // The names are gone; bring the column back empty.
      migrationBuilder.AddColumn<string>(
          name: "Name",
          table: "Sheets",
          type: "character varying(255)",
          maxLength: 255,
          nullable: true);
    }
  }
}