using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Scrinium.Infrastructure.Persistence.Migrations
{
  /// <inheritdoc />
  public partial class InitialCreate : Migration
  {
    private static readonly string[] OutboxMessagesProcessedAtCreatedAt = ["ProcessedAt", "CreatedAt"];
    private static readonly string[] SheetsParentSheetIdSequenceNumber = ["ParentSheetId", "SequenceNumber"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
      migrationBuilder.CreateTable(
          name: "Acls",
          columns: table => new
          {
            Id = table.Column<Guid>(type: "uuid", nullable: false),
            ResourceId = table.Column<Guid>(type: "uuid", nullable: false),
            PrincipalToken = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false)
          },
          constraints: table =>
          {
            table.PrimaryKey("PK_Acls", x => x.Id);
          });

      migrationBuilder.CreateTable(
          name: "OutboxMessages",
          columns: table => new
          {
            Id = table.Column<Guid>(type: "uuid", nullable: false),
            Type = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
            Payload = table.Column<string>(type: "text", nullable: false),
            CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
            ProcessedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
            Attempts = table.Column<int>(type: "integer", nullable: false),
            LastError = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true)
          },
          constraints: table =>
          {
            table.PrimaryKey("PK_OutboxMessages", x => x.Id);
          });

      migrationBuilder.CreateTable(
          name: "SourceFiles",
          columns: table => new
          {
            Id = table.Column<Guid>(type: "uuid", nullable: false),
            BlobKey = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
            FileName = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
            ContentType = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
            SizeBytes = table.Column<long>(type: "bigint", nullable: false),
            ContentHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
            PageCount = table.Column<int>(type: "integer", nullable: true),
            ConvertedFromId = table.Column<Guid>(type: "uuid", nullable: true)
          },
          constraints: table =>
          {
            table.PrimaryKey("PK_SourceFiles", x => x.Id);
            table.ForeignKey(
                      name: "FK_SourceFiles_SourceFiles_ConvertedFromId",
                      column: x => x.ConvertedFromId,
                      principalTable: "SourceFiles",
                      principalColumn: "Id",
                      onDelete: ReferentialAction.Restrict);
          });

      migrationBuilder.CreateTable(
          name: "Tags",
          columns: table => new
          {
            Id = table.Column<Guid>(type: "uuid", nullable: false),
            Label = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
            CreatedBy = table.Column<Guid>(type: "uuid", nullable: false)
          },
          constraints: table =>
          {
            table.PrimaryKey("PK_Tags", x => x.Id);
          });

      migrationBuilder.CreateTable(
          name: "Users",
          columns: table => new
          {
            Id = table.Column<Guid>(type: "uuid", nullable: false),
            Username = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
            Email = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true)
          },
          constraints: table =>
          {
            table.PrimaryKey("PK_Users", x => x.Id);
          });

      migrationBuilder.CreateTable(
          name: "Sheets",
          columns: table => new
          {
            Id = table.Column<Guid>(type: "uuid", nullable: false),
            ParentSheetId = table.Column<Guid>(type: "uuid", nullable: true),
            SequenceNumber = table.Column<int>(type: "integer", nullable: false),
            SourceFileId = table.Column<Guid>(type: "uuid", nullable: false),
            SourceIndex = table.Column<int>(type: "integer", nullable: false),
            Name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true)
          },
          constraints: table =>
          {
            table.PrimaryKey("PK_Sheets", x => x.Id);
            table.ForeignKey(
                      name: "FK_Sheets_Sheets_ParentSheetId",
                      column: x => x.ParentSheetId,
                      principalTable: "Sheets",
                      principalColumn: "Id",
                      onDelete: ReferentialAction.Restrict);
            table.ForeignKey(
                      name: "FK_Sheets_SourceFiles_SourceFileId",
                      column: x => x.SourceFileId,
                      principalTable: "SourceFiles",
                      principalColumn: "Id",
                      onDelete: ReferentialAction.Restrict);
          });

      migrationBuilder.CreateIndex(
          name: "IX_Acls_ResourceId",
          table: "Acls",
          column: "ResourceId");

      migrationBuilder.CreateIndex(
          name: "IX_OutboxMessages_ProcessedAt_CreatedAt",
          table: "OutboxMessages",
          columns: OutboxMessagesProcessedAtCreatedAt);

      migrationBuilder.CreateIndex(
          name: "IX_Sheets_ParentSheetId_SequenceNumber",
          table: "Sheets",
          columns: SheetsParentSheetIdSequenceNumber,
          unique: true);

      migrationBuilder.CreateIndex(
          name: "IX_Sheets_SourceFileId",
          table: "Sheets",
          column: "SourceFileId");

      migrationBuilder.CreateIndex(
          name: "IX_SourceFiles_ContentHash",
          table: "SourceFiles",
          column: "ContentHash");

      migrationBuilder.CreateIndex(
          name: "IX_SourceFiles_ConvertedFromId",
          table: "SourceFiles",
          column: "ConvertedFromId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
      migrationBuilder.DropTable(
          name: "Acls");

      migrationBuilder.DropTable(
          name: "OutboxMessages");

      migrationBuilder.DropTable(
          name: "Sheets");

      migrationBuilder.DropTable(
          name: "Tags");

      migrationBuilder.DropTable(
          name: "Users");

      migrationBuilder.DropTable(
          name: "SourceFiles");
    }
  }
}