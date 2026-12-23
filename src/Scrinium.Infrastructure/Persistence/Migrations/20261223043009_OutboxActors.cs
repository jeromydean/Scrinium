using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Scrinium.Infrastructure.Persistence.Migrations
{
  /// <inheritdoc />
  public partial class OutboxActors : Migration
  {
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
      migrationBuilder.AddColumn<int>(
          name: "ActorKind",
          table: "OutboxMessages",
          type: "integer",
          nullable: false,
          defaultValue: 0);

      migrationBuilder.AddColumn<Guid>(
          name: "ActorPrincipalId",
          table: "OutboxMessages",
          type: "uuid",
          nullable: false,
          defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

      migrationBuilder.AddColumn<string>(
          name: "ClientId",
          table: "OutboxMessages",
          type: "character varying(255)",
          maxLength: 255,
          nullable: true);

      migrationBuilder.AddColumn<string>(
          name: "IpAddress",
          table: "OutboxMessages",
          type: "character varying(64)",
          maxLength: 64,
          nullable: true);

      migrationBuilder.AddColumn<DateTimeOffset>(
          name: "OccurredAt",
          table: "OutboxMessages",
          type: "timestamp with time zone",
          nullable: false,
          defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)));
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
      migrationBuilder.DropColumn(
          name: "ActorKind",
          table: "OutboxMessages");

      migrationBuilder.DropColumn(
          name: "ActorPrincipalId",
          table: "OutboxMessages");

      migrationBuilder.DropColumn(
          name: "ClientId",
          table: "OutboxMessages");

      migrationBuilder.DropColumn(
          name: "IpAddress",
          table: "OutboxMessages");

      migrationBuilder.DropColumn(
          name: "OccurredAt",
          table: "OutboxMessages");
    }
  }
}