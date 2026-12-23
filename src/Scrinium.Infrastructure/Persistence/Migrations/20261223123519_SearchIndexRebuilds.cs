using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Scrinium.Infrastructure.Persistence.Migrations
{
  /// <inheritdoc />
  public partial class SearchIndexRebuilds : Migration
  {
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
      migrationBuilder.CreateTable(
          name: "SearchIndexRebuilds",
          columns: table => new
          {
            Id = table.Column<Guid>(type: "uuid", nullable: false),
            State = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
            TargetIndex = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
            Shards = table.Column<int>(type: "integer", nullable: false),
            Replicas = table.Column<int>(type: "integer", nullable: false),
            RefreshInterval = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
            RequestedBy = table.Column<Guid>(type: "uuid", nullable: false),
            RequestedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
            StartedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
            FinishedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
            Total = table.Column<long>(type: "bigint", nullable: false),
            Done = table.Column<long>(type: "bigint", nullable: false),
            LastKey = table.Column<Guid>(type: "uuid", nullable: true),
            LastError = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
            CancelRequested = table.Column<bool>(type: "boolean", nullable: false),
            LockedBy = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
            LockedUntil = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
          },
          constraints: table =>
          {
            table.PrimaryKey("PK_SearchIndexRebuilds", x => x.Id);
          });

      migrationBuilder.CreateIndex(
          name: "IX_SearchIndexRebuilds_RequestedAt",
          table: "SearchIndexRebuilds",
          column: "RequestedAt");

      // At most one active rebuild (ADMIN-1). EF can't model an index over a constant, so it is written here.
      migrationBuilder.Sql(
          """
                CREATE UNIQUE INDEX "IX_SearchIndexRebuilds_OneActive" ON "SearchIndexRebuilds" ((1))
                WHERE "State" IN ('Requested', 'Building', 'Finishing');
                """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
      migrationBuilder.DropTable(
          name: "SearchIndexRebuilds");
    }
  }
}