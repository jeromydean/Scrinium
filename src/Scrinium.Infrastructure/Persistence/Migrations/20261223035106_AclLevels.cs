using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Scrinium.Infrastructure.Persistence.Migrations
{
  /// <inheritdoc />
  public partial class AclLevels : Migration
  {
    private static readonly string[] AclsPrincipalTokenLevel = ["PrincipalToken", "Level"];
    private static readonly string[] AclsResourceIdPrincipalToken = ["ResourceId", "PrincipalToken"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
      migrationBuilder.DropIndex(
          name: "IX_Acls_ResourceId",
          table: "Acls");

      migrationBuilder.AddColumn<DateTimeOffset>(
          name: "CreatedAt",
          table: "Acls",
          type: "timestamp with time zone",
          nullable: false,
          defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)));

      migrationBuilder.AddColumn<Guid>(
          name: "CreatedBy",
          table: "Acls",
          type: "uuid",
          nullable: true);

      migrationBuilder.AddColumn<int>(
          name: "Level",
          table: "Acls",
          type: "integer",
          nullable: false,
          defaultValue: 0);

      migrationBuilder.AddColumn<int>(
          name: "Source",
          table: "Acls",
          type: "integer",
          nullable: false,
          defaultValue: 0);

      migrationBuilder.AddColumn<Guid>(
          name: "SourceRuleId",
          table: "Acls",
          type: "uuid",
          nullable: true);

      migrationBuilder.CreateIndex(
          name: "IX_Acls_PrincipalToken_Level",
          table: "Acls",
          columns: AclsPrincipalTokenLevel);

      migrationBuilder.CreateIndex(
          name: "IX_Acls_ResourceId_PrincipalToken",
          table: "Acls",
          columns: AclsResourceIdPrincipalToken,
          unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
      migrationBuilder.DropIndex(
          name: "IX_Acls_PrincipalToken_Level",
          table: "Acls");

      migrationBuilder.DropIndex(
          name: "IX_Acls_ResourceId_PrincipalToken",
          table: "Acls");

      migrationBuilder.DropColumn(
          name: "CreatedAt",
          table: "Acls");

      migrationBuilder.DropColumn(
          name: "CreatedBy",
          table: "Acls");

      migrationBuilder.DropColumn(
          name: "Level",
          table: "Acls");

      migrationBuilder.DropColumn(
          name: "Source",
          table: "Acls");

      migrationBuilder.DropColumn(
          name: "SourceRuleId",
          table: "Acls");

      migrationBuilder.CreateIndex(
          name: "IX_Acls_ResourceId",
          table: "Acls",
          column: "ResourceId");
    }
  }
}