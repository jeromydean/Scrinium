using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Scrinium.Infrastructure.Persistence.Migrations
{
  /// <inheritdoc />
  public partial class BundleAnchorSheet : Migration
  {
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
      migrationBuilder.AddColumn<Guid>(
          name: "AnchorSheetId",
          table: "Bundles",
          type: "uuid",
          nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
      migrationBuilder.DropColumn(
          name: "AnchorSheetId",
          table: "Bundles");
    }
  }
}