using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Scrinium.Infrastructure.Persistence.Migrations
{
  /// <inheritdoc />
  public partial class DocumentStatusAssigneeDates : Migration
  {
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
      migrationBuilder.AddColumn<DateTime>(
          name: "NotBefore",
          table: "OutboxDeliveries",
          type: "timestamp with time zone",
          nullable: true);

      migrationBuilder.AddColumn<Guid>(
          name: "AssignedToId",
          table: "Bundles",
          type: "uuid",
          nullable: true);

      migrationBuilder.AddColumn<DateOnly>(
          name: "DocumentDate",
          table: "Bundles",
          type: "date",
          nullable: true);

      migrationBuilder.AddColumn<DateOnly>(
          name: "DueDate",
          table: "Bundles",
          type: "date",
          nullable: true);

      migrationBuilder.AddColumn<DateOnly>(
          name: "ExpiresDate",
          table: "Bundles",
          type: "date",
          nullable: true);

      migrationBuilder.AddColumn<DateTimeOffset>(
          name: "StatusChangedAt",
          table: "Bundles",
          type: "timestamp with time zone",
          nullable: true);

      migrationBuilder.AddColumn<Guid>(
          name: "StatusId",
          table: "Bundles",
          type: "uuid",
          nullable: true);

      migrationBuilder.CreateTable(
          name: "Statuses",
          columns: table => new
          {
            Id = table.Column<Guid>(type: "uuid", nullable: false),
            Name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
            NameKey = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
            Description = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
            Category = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
            CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            CreatedBy = table.Column<Guid>(type: "uuid", nullable: false),
            ArchivedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
          },
          constraints: table =>
          {
            table.PrimaryKey("PK_Statuses", x => x.Id);
          });

      migrationBuilder.CreateTable(
          name: "DocumentTypeStatuses",
          columns: table => new
          {
            DocumentTypeId = table.Column<Guid>(type: "uuid", nullable: false),
            StatusId = table.Column<Guid>(type: "uuid", nullable: false),
            Position = table.Column<int>(type: "integer", nullable: false)
          },
          constraints: table =>
          {
            table.PrimaryKey("PK_DocumentTypeStatuses", x => new { x.DocumentTypeId, x.StatusId });
            table.ForeignKey(
                      name: "FK_DocumentTypeStatuses_DocumentTypes_DocumentTypeId",
                      column: x => x.DocumentTypeId,
                      principalTable: "DocumentTypes",
                      principalColumn: "Id",
                      onDelete: ReferentialAction.Cascade);
            table.ForeignKey(
                      name: "FK_DocumentTypeStatuses_Statuses_StatusId",
                      column: x => x.StatusId,
                      principalTable: "Statuses",
                      principalColumn: "Id",
                      onDelete: ReferentialAction.Restrict);
          });

      migrationBuilder.CreateIndex(
          name: "IX_Bundles_AssignedToId",
          table: "Bundles",
          column: "AssignedToId");

      migrationBuilder.CreateIndex(
          name: "IX_Bundles_StatusId",
          table: "Bundles",
          column: "StatusId");

      migrationBuilder.CreateIndex(
          name: "IX_DocumentTypeStatuses_StatusId",
          table: "DocumentTypeStatuses",
          column: "StatusId");

      migrationBuilder.CreateIndex(
          name: "IX_Statuses_NameKey",
          table: "Statuses",
          column: "NameKey",
          unique: true);

      migrationBuilder.AddForeignKey(
          name: "FK_Bundles_Principals_AssignedToId",
          table: "Bundles",
          column: "AssignedToId",
          principalTable: "Principals",
          principalColumn: "Id",
          onDelete: ReferentialAction.Restrict);

      migrationBuilder.AddForeignKey(
          name: "FK_Bundles_Statuses_StatusId",
          table: "Bundles",
          column: "StatusId",
          principalTable: "Statuses",
          principalColumn: "Id",
          onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
      migrationBuilder.DropForeignKey(
          name: "FK_Bundles_Principals_AssignedToId",
          table: "Bundles");

      migrationBuilder.DropForeignKey(
          name: "FK_Bundles_Statuses_StatusId",
          table: "Bundles");

      migrationBuilder.DropTable(
          name: "DocumentTypeStatuses");

      migrationBuilder.DropTable(
          name: "Statuses");

      migrationBuilder.DropIndex(
          name: "IX_Bundles_AssignedToId",
          table: "Bundles");

      migrationBuilder.DropIndex(
          name: "IX_Bundles_StatusId",
          table: "Bundles");

      migrationBuilder.DropColumn(
          name: "AssignedToId",
          table: "Bundles");

      migrationBuilder.DropColumn(
          name: "DocumentDate",
          table: "Bundles");

      migrationBuilder.DropColumn(
          name: "DueDate",
          table: "Bundles");

      migrationBuilder.DropColumn(
          name: "ExpiresDate",
          table: "Bundles");

      migrationBuilder.DropColumn(
          name: "StatusChangedAt",
          table: "Bundles");

      migrationBuilder.DropColumn(
          name: "StatusId",
          table: "Bundles");

      migrationBuilder.DropColumn(
          name: "NotBefore",
          table: "OutboxDeliveries");
    }
  }
}