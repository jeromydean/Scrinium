using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Scrinium.Infrastructure.Persistence.Migrations
{
  /// <inheritdoc />
  public partial class TagsAndDocumentTypes : Migration
  {
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
      migrationBuilder.RenameColumn(
          name: "Label",
          table: "Tags",
          newName: "NameKey");

      migrationBuilder.AddColumn<DateTimeOffset>(
          name: "ArchivedAt",
          table: "Tags",
          type: "timestamp with time zone",
          nullable: true);

      migrationBuilder.AddColumn<string>(
          name: "Color",
          table: "Tags",
          type: "character varying(20)",
          maxLength: 20,
          nullable: false,
          defaultValue: "");

      migrationBuilder.AddColumn<DateTimeOffset>(
          name: "CreatedAt",
          table: "Tags",
          type: "timestamp with time zone",
          nullable: false,
          defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)));

      migrationBuilder.AddColumn<string>(
          name: "Description",
          table: "Tags",
          type: "character varying(200)",
          maxLength: 200,
          nullable: true);

      migrationBuilder.AddColumn<string>(
          name: "Name",
          table: "Tags",
          type: "character varying(50)",
          maxLength: 50,
          nullable: false,
          defaultValue: "");

      migrationBuilder.AddColumn<Guid>(
          name: "DocumentTypeId",
          table: "Bundles",
          type: "uuid",
          nullable: true);

      migrationBuilder.CreateTable(
          name: "BundleTags",
          columns: table => new
          {
            BundleId = table.Column<Guid>(type: "uuid", nullable: false),
            TagId = table.Column<Guid>(type: "uuid", nullable: false),
            AddedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            AddedBy = table.Column<Guid>(type: "uuid", nullable: false)
          },
          constraints: table =>
          {
            table.PrimaryKey("PK_BundleTags", x => new { x.BundleId, x.TagId });
            table.ForeignKey(
                      name: "FK_BundleTags_Bundles_BundleId",
                      column: x => x.BundleId,
                      principalTable: "Bundles",
                      principalColumn: "Id",
                      onDelete: ReferentialAction.Cascade);
            table.ForeignKey(
                      name: "FK_BundleTags_Tags_TagId",
                      column: x => x.TagId,
                      principalTable: "Tags",
                      principalColumn: "Id",
                      onDelete: ReferentialAction.Restrict);
          });

      migrationBuilder.CreateTable(
          name: "DocumentTypes",
          columns: table => new
          {
            Id = table.Column<Guid>(type: "uuid", nullable: false),
            Name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
            NameKey = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
            Description = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
            CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            CreatedBy = table.Column<Guid>(type: "uuid", nullable: false),
            ArchivedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
          },
          constraints: table =>
          {
            table.PrimaryKey("PK_DocumentTypes", x => x.Id);
          });

      migrationBuilder.CreateIndex(
          name: "IX_Tags_NameKey",
          table: "Tags",
          column: "NameKey",
          unique: true);

      migrationBuilder.CreateIndex(
          name: "IX_Bundles_DocumentTypeId",
          table: "Bundles",
          column: "DocumentTypeId");

      migrationBuilder.CreateIndex(
          name: "IX_BundleTags_TagId",
          table: "BundleTags",
          column: "TagId");

      migrationBuilder.CreateIndex(
          name: "IX_DocumentTypes_NameKey",
          table: "DocumentTypes",
          column: "NameKey",
          unique: true);

      migrationBuilder.AddForeignKey(
          name: "FK_Bundles_DocumentTypes_DocumentTypeId",
          table: "Bundles",
          column: "DocumentTypeId",
          principalTable: "DocumentTypes",
          principalColumn: "Id",
          onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
      migrationBuilder.DropForeignKey(
          name: "FK_Bundles_DocumentTypes_DocumentTypeId",
          table: "Bundles");

      migrationBuilder.DropTable(
          name: "BundleTags");

      migrationBuilder.DropTable(
          name: "DocumentTypes");

      migrationBuilder.DropIndex(
          name: "IX_Tags_NameKey",
          table: "Tags");

      migrationBuilder.DropIndex(
          name: "IX_Bundles_DocumentTypeId",
          table: "Bundles");

      migrationBuilder.DropColumn(
          name: "ArchivedAt",
          table: "Tags");

      migrationBuilder.DropColumn(
          name: "Color",
          table: "Tags");

      migrationBuilder.DropColumn(
          name: "CreatedAt",
          table: "Tags");

      migrationBuilder.DropColumn(
          name: "Description",
          table: "Tags");

      migrationBuilder.DropColumn(
          name: "Name",
          table: "Tags");

      migrationBuilder.DropColumn(
          name: "DocumentTypeId",
          table: "Bundles");

      migrationBuilder.RenameColumn(
          name: "NameKey",
          table: "Tags",
          newName: "Label");
    }
  }
}