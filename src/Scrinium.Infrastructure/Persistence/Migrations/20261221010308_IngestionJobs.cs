using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Scrinium.Infrastructure.Persistence.Migrations
{
  /// <inheritdoc />
  public partial class IngestionJobs : Migration
  {
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
      migrationBuilder.AddColumn<string>(
          name: "Status",
          table: "SourceFiles",
          type: "character varying(20)",
          maxLength: 20,
          nullable: false,
          defaultValue: "Ready");

      migrationBuilder.CreateTable(
          name: "IngestionJobs",
          columns: table => new
          {
            Id = table.Column<Guid>(type: "uuid", nullable: false),
            SourceFileId = table.Column<Guid>(type: "uuid", nullable: false),
            BundleId = table.Column<Guid>(type: "uuid", nullable: false),
            OwnsSourceFile = table.Column<bool>(type: "boolean", nullable: false),
            UploadedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            UploadedBy = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
            Stage = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
            Attempts = table.Column<int>(type: "integer", nullable: false),
            NotBefore = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
            LockedUntil = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
            LockedBy = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
            LastError = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
            RejectionReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
            CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
            UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
          },
          constraints: table =>
          {
            table.PrimaryKey("PK_IngestionJobs", x => x.Id);
            table.ForeignKey(
                      name: "FK_IngestionJobs_SourceFiles_SourceFileId",
                      column: x => x.SourceFileId,
                      principalTable: "SourceFiles",
                      principalColumn: "Id",
                      onDelete: ReferentialAction.Restrict);
          });

      migrationBuilder.CreateIndex(
          name: "IX_IngestionJobs_BundleId",
          table: "IngestionJobs",
          column: "BundleId");

      migrationBuilder.CreateIndex(
          name: "IX_IngestionJobs_NotBefore",
          table: "IngestionJobs",
          column: "NotBefore",
          filter: "\"Stage\" NOT IN ('Done', 'Failed')");

      migrationBuilder.CreateIndex(
          name: "IX_IngestionJobs_SourceFileId",
          table: "IngestionJobs",
          column: "SourceFileId");

      // Wakes listening processing workers (PostgresNotifySignal) when a job is queued or its due time
      // moves. Once per statement; PostgreSQL folds identical notifications of a transaction into one.
      migrationBuilder.Sql("""
                CREATE FUNCTION ingestion_notify() RETURNS trigger
                LANGUAGE plpgsql AS $$
                BEGIN
                  PERFORM pg_notify('scrinium_ingestion', '');
                  RETURN NULL;
                END;
                $$;

                CREATE TRIGGER "IngestionJobs_Notify"
                AFTER INSERT OR UPDATE OF "NotBefore" ON "IngestionJobs"
                FOR EACH STATEMENT EXECUTE FUNCTION ingestion_notify();
                """);

      // Queue depth per stage, for an autoscaler that can run a query (e.g. KEDA's PostgreSQL scaler).
      migrationBuilder.Sql("""
                CREATE VIEW ingestion_queue AS
                SELECT "Stage" AS stage,
                       count(*) AS jobs,
                       count(*) FILTER (WHERE "NotBefore" <= now()) AS due,
                       min("CreatedAt") AS oldest_created_at
                FROM "IngestionJobs"
                WHERE "Stage" NOT IN ('Done', 'Failed')
                GROUP BY "Stage";
                """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
      migrationBuilder.Sql("""
                DROP VIEW IF EXISTS ingestion_queue;
                DROP TRIGGER IF EXISTS "IngestionJobs_Notify" ON "IngestionJobs";
                DROP FUNCTION IF EXISTS ingestion_notify();
                """);

      migrationBuilder.DropTable(
          name: "IngestionJobs");

      migrationBuilder.DropColumn(
          name: "Status",
          table: "SourceFiles");
    }
  }
}