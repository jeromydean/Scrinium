using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Scrinium.Infrastructure.Persistence.Migrations
{
  /// <inheritdoc />
  public partial class BundleProperties : Migration
  {
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
      migrationBuilder.AddColumn<DateTimeOffset>(
          name: "PropertiesChangedAt",
          table: "Bundles",
          type: "timestamp with time zone",
          nullable: true);

      migrationBuilder.AddColumn<Guid>(
          name: "PropertiesChangedBy",
          table: "Bundles",
          type: "uuid",
          nullable: true);

      migrationBuilder.AddColumn<long>(
          name: "PropertiesVersion",
          table: "Bundles",
          type: "bigint",
          nullable: false,
          defaultValue: 1L);

      migrationBuilder.AddColumn<string>(
          name: "Title",
          table: "Bundles",
          type: "character varying(200)",
          maxLength: 200,
          nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
      migrationBuilder.DropColumn(
          name: "PropertiesChangedAt",
          table: "Bundles");

      migrationBuilder.DropColumn(
          name: "PropertiesChangedBy",
          table: "Bundles");

      migrationBuilder.DropColumn(
          name: "PropertiesVersion",
          table: "Bundles");

      migrationBuilder.DropColumn(
          name: "Title",
          table: "Bundles");
    }
  }
}