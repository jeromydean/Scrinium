using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Scrinium.Infrastructure.Persistence.Migrations
{
  /// <inheritdoc />
  public partial class OutboxEventLog : Migration
  {
    private static readonly string[] OutboxDeliveriesConsumerCreatedAt = ["Consumer", "CreatedAt"];
    private static readonly string[] OutboxMessagesProcessedAtCreatedAt = ["ProcessedAt", "CreatedAt"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
      migrationBuilder.CreateTable(
          name: "OutboxDeliveries",
          columns: table => new
          {
            MessageId = table.Column<Guid>(type: "uuid", nullable: false),
            Consumer = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
            CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
            Attempts = table.Column<int>(type: "integer", nullable: false),
            LastError = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
            LockedUntil = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
            LockedBy = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
            ProcessedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
          },
          constraints: table =>
          {
            table.PrimaryKey("PK_OutboxDeliveries", x => new { x.MessageId, x.Consumer });
            table.ForeignKey(
                      name: "FK_OutboxDeliveries_OutboxMessages_MessageId",
                      column: x => x.MessageId,
                      principalTable: "OutboxMessages",
                      principalColumn: "Id",
                      onDelete: ReferentialAction.Cascade);
          });

      migrationBuilder.CreateIndex(
          name: "IX_OutboxDeliveries_Consumer_CreatedAt",
          table: "OutboxDeliveries",
          columns: OutboxDeliveriesConsumerCreatedAt,
          filter: "\"ProcessedAt\" IS NULL");

      // One search-indexer delivery per existing message, carrying its progress over,
      // before those columns are dropped (every existing message is SheetIndexed or SheetRemoved).
      migrationBuilder.Sql("""
                INSERT INTO "OutboxDeliveries" ("MessageId", "Consumer", "CreatedAt", "Attempts", "LastError", "ProcessedAt")
                SELECT "Id", 'search-indexer', "CreatedAt", "Attempts", "LastError", "ProcessedAt"
                FROM "OutboxMessages";
                """);

      migrationBuilder.DropIndex(
          name: "IX_OutboxMessages_ProcessedAt_CreatedAt",
          table: "OutboxMessages");

      migrationBuilder.DropColumn(
          name: "Attempts",
          table: "OutboxMessages");

      migrationBuilder.DropColumn(
          name: "LastError",
          table: "OutboxMessages");

      migrationBuilder.DropColumn(
          name: "ProcessedAt",
          table: "OutboxMessages");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
      migrationBuilder.AddColumn<int>(
          name: "Attempts",
          table: "OutboxMessages",
          type: "integer",
          nullable: false,
          defaultValue: 0);

      migrationBuilder.AddColumn<string>(
          name: "LastError",
          table: "OutboxMessages",
          type: "character varying(2000)",
          maxLength: 2000,
          nullable: true);

      migrationBuilder.AddColumn<DateTime>(
          name: "ProcessedAt",
          table: "OutboxMessages",
          type: "timestamp with time zone",
          nullable: true);

      migrationBuilder.Sql("""
                UPDATE "OutboxMessages" AS m
                SET "Attempts" = d."Attempts", "LastError" = d."LastError", "ProcessedAt" = d."ProcessedAt"
                FROM "OutboxDeliveries" AS d
                WHERE d."MessageId" = m."Id" AND d."Consumer" = 'search-indexer';
                """);

      migrationBuilder.DropTable(
          name: "OutboxDeliveries");

      migrationBuilder.CreateIndex(
          name: "IX_OutboxMessages_ProcessedAt_CreatedAt",
          table: "OutboxMessages",
          columns: OutboxMessagesProcessedAtCreatedAt);
    }
  }
}