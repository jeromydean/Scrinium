using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Scrinium.Infrastructure.Persistence.Migrations
{
  /// <inheritdoc />
  public partial class BundlesTable : Migration
  {
    private static readonly string[] SheetsBundleIdPosition = ["BundleId", "Position"];
    private static readonly string[] SheetsParentSheetIdSequenceNumber = ["ParentSheetId", "SequenceNumber"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
      // Development phase (AGENTS.md): old root/child sheets are not migrated. Clear them so the new
      // foreign keys can be added; reset the dev stack (down.ps1 -Volumes) for a clean start.
      migrationBuilder.Sql("""
                DELETE FROM "Acls";
                DELETE FROM "Sheets";
                """);

      migrationBuilder.DropForeignKey(
          name: "FK_Sheets_Sheets_ParentSheetId",
          table: "Sheets");

      migrationBuilder.DropIndex(
          name: "IX_Sheets_DocumentNumber",
          table: "Sheets");

      migrationBuilder.DropIndex(
          name: "IX_Sheets_ParentSheetId_SequenceNumber",
          table: "Sheets");

      migrationBuilder.DropColumn(
          name: "DocumentNumber",
          table: "Sheets");

      migrationBuilder.DropColumn(
          name: "ParentSheetId",
          table: "Sheets");

      migrationBuilder.DropColumn(
          name: "SequenceNumber",
          table: "Sheets");

      migrationBuilder.AlterColumn<string>(
          name: "UploadedBy",
          table: "Sheets",
          type: "character varying(255)",
          maxLength: 255,
          nullable: false,
          defaultValue: "",
          oldClrType: typeof(string),
          oldType: "character varying(255)",
          oldMaxLength: 255,
          oldNullable: true);

      migrationBuilder.AlterColumn<DateTimeOffset>(
          name: "UploadedAt",
          table: "Sheets",
          type: "timestamp with time zone",
          nullable: false,
          defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)),
          oldClrType: typeof(DateTimeOffset),
          oldType: "timestamp with time zone",
          oldNullable: true);

      migrationBuilder.AddColumn<Guid>(
          name: "BundleId",
          table: "Sheets",
          type: "uuid",
          nullable: false,
          defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

      migrationBuilder.AddColumn<long>(
          name: "Position",
          table: "Sheets",
          type: "bigint",
          nullable: false,
          defaultValue: 0L);

      migrationBuilder.CreateTable(
          name: "Bundles",
          columns: table => new
          {
            Id = table.Column<Guid>(type: "uuid", nullable: false),
            DocumentNumber = table.Column<long>(type: "bigint", nullable: false),
            CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            CreatedBy = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
            UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
          },
          constraints: table =>
          {
            table.PrimaryKey("PK_Bundles", x => x.Id);
          });

      migrationBuilder.CreateIndex(
          name: "IX_Sheets_BundleId_Position",
          table: "Sheets",
          columns: SheetsBundleIdPosition,
          unique: true);

      migrationBuilder.CreateIndex(
          name: "IX_Bundles_DocumentNumber",
          table: "Bundles",
          column: "DocumentNumber",
          unique: true);

      migrationBuilder.AddForeignKey(
          name: "FK_Acls_Bundles_ResourceId",
          table: "Acls",
          column: "ResourceId",
          principalTable: "Bundles",
          principalColumn: "Id",
          onDelete: ReferentialAction.Cascade);

      migrationBuilder.AddForeignKey(
          name: "FK_Sheets_Bundles_BundleId",
          table: "Sheets",
          column: "BundleId",
          principalTable: "Bundles",
          principalColumn: "Id",
          onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
      migrationBuilder.DropForeignKey(
          name: "FK_Acls_Bundles_ResourceId",
          table: "Acls");

      migrationBuilder.DropForeignKey(
          name: "FK_Sheets_Bundles_BundleId",
          table: "Sheets");

      migrationBuilder.DropTable(
          name: "Bundles");

      migrationBuilder.DropIndex(
          name: "IX_Sheets_BundleId_Position",
          table: "Sheets");

      migrationBuilder.DropColumn(
          name: "BundleId",
          table: "Sheets");

      migrationBuilder.DropColumn(
          name: "Position",
          table: "Sheets");

      migrationBuilder.AlterColumn<string>(
          name: "UploadedBy",
          table: "Sheets",
          type: "character varying(255)",
          maxLength: 255,
          nullable: true,
          oldClrType: typeof(string),
          oldType: "character varying(255)",
          oldMaxLength: 255);

      migrationBuilder.AlterColumn<DateTimeOffset>(
          name: "UploadedAt",
          table: "Sheets",
          type: "timestamp with time zone",
          nullable: true,
          oldClrType: typeof(DateTimeOffset),
          oldType: "timestamp with time zone");

      migrationBuilder.AddColumn<long>(
          name: "DocumentNumber",
          table: "Sheets",
          type: "bigint",
          nullable: true);

      migrationBuilder.AddColumn<Guid>(
          name: "ParentSheetId",
          table: "Sheets",
          type: "uuid",
          nullable: true);

      migrationBuilder.AddColumn<int>(
          name: "SequenceNumber",
          table: "Sheets",
          type: "integer",
          nullable: false,
          defaultValue: 0);

      migrationBuilder.CreateIndex(
          name: "IX_Sheets_DocumentNumber",
          table: "Sheets",
          column: "DocumentNumber",
          unique: true);

      migrationBuilder.CreateIndex(
          name: "IX_Sheets_ParentSheetId_SequenceNumber",
          table: "Sheets",
          columns: SheetsParentSheetIdSequenceNumber,
          unique: true);

      migrationBuilder.AddForeignKey(
          name: "FK_Sheets_Sheets_ParentSheetId",
          table: "Sheets",
          column: "ParentSheetId",
          principalTable: "Sheets",
          principalColumn: "Id",
          onDelete: ReferentialAction.Restrict);
    }
  }
}