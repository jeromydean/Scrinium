using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Scrinium.Infrastructure.Persistence.Migrations
{
  /// <inheritdoc />
  public partial class RenditionRequests : Migration
  {
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
      migrationBuilder.CreateTable(
          name: "RenditionRequests",
          columns: table => new
          {
            SourceFileId = table.Column<Guid>(type: "uuid", nullable: false),
            SourceIndex = table.Column<int>(type: "integer", nullable: false),
            Kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
            RequestedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
            LeaseOwner = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
            LeaseUntil = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
            Attempts = table.Column<int>(type: "integer", nullable: false),
            NotBefore = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
            FailedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
            LastError = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true)
          },
          constraints: table =>
          {
            table.PrimaryKey("PK_RenditionRequests", x => new { x.SourceFileId, x.SourceIndex, x.Kind });
            table.ForeignKey(
                      name: "FK_RenditionRequests_SourceFiles_SourceFileId",
                      column: x => x.SourceFileId,
                      principalTable: "SourceFiles",
                      principalColumn: "Id",
                      onDelete: ReferentialAction.Cascade);
          });

      migrationBuilder.CreateIndex(
          name: "IX_RenditionRequests_NotBefore",
          table: "RenditionRequests",
          column: "NotBefore",
          filter: "\"FailedAt\" IS NULL");

      // Wakes listening processing workers (PostgresNotifySignal, NotifyChannel.Processing) when a
      // rendition is requested or a retry is scheduled. Once per statement, like IngestionJobs_Notify.
      migrationBuilder.Sql("""
                CREATE FUNCTION rendering_notify() RETURNS trigger
                LANGUAGE plpgsql AS $$
                BEGIN
                  PERFORM pg_notify('scrinium_rendering', '');
                  RETURN NULL;
                END;
                $$;

                CREATE TRIGGER "RenditionRequests_Notify"
                AFTER INSERT OR UPDATE OF "NotBefore" ON "RenditionRequests"
                FOR EACH STATEMENT EXECUTE FUNCTION rendering_notify();
                """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
      migrationBuilder.Sql("""
                DROP TRIGGER IF EXISTS "RenditionRequests_Notify" ON "RenditionRequests";
                DROP FUNCTION IF EXISTS rendering_notify();
                """);

      migrationBuilder.DropTable(
          name: "RenditionRequests");
    }
  }
}