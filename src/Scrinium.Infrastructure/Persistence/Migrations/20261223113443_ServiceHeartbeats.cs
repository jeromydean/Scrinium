using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Scrinium.Infrastructure.Persistence.Migrations
{
  /// <inheritdoc />
  public partial class ServiceHeartbeats : Migration
  {
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
      migrationBuilder.CreateTable(
          name: "ServiceHeartbeats",
          columns: table => new
          {
            InstanceId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
            Service = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
            Host = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
            Version = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
            StartedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
            ReportedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
            LastSeenAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
            StoppedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
            MigrationId = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: true),
            Checks = table.Column<string>(type: "text", nullable: false),
            CurrentWork = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true)
          },
          constraints: table =>
          {
            table.PrimaryKey("PK_ServiceHeartbeats", x => x.InstanceId);
          });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
      migrationBuilder.DropTable(
          name: "ServiceHeartbeats");
    }
  }
}