using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Scrinium.Infrastructure.Persistence.Migrations
{
  /// <inheritdoc />
  public partial class RoleMappings : Migration
  {
    private static readonly string[] RoleMappingsRoleIdPrincipalId = ["RoleId", "PrincipalId"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
      migrationBuilder.CreateTable(
          name: "RoleMappings",
          columns: table => new
          {
            Id = table.Column<Guid>(type: "uuid", nullable: false),
            RoleId = table.Column<Guid>(type: "uuid", nullable: false),
            PrincipalId = table.Column<Guid>(type: "uuid", nullable: false),
            Source = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
            CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            CreatedBy = table.Column<Guid>(type: "uuid", nullable: true)
          },
          constraints: table =>
          {
            table.PrimaryKey("PK_RoleMappings", x => x.Id);
            table.ForeignKey(
                      name: "FK_RoleMappings_Principals_PrincipalId",
                      column: x => x.PrincipalId,
                      principalTable: "Principals",
                      principalColumn: "Id",
                      onDelete: ReferentialAction.Cascade);
            table.ForeignKey(
                      name: "FK_RoleMappings_Principals_RoleId",
                      column: x => x.RoleId,
                      principalTable: "Principals",
                      principalColumn: "Id",
                      onDelete: ReferentialAction.Cascade);
          });

      migrationBuilder.CreateIndex(
          name: "IX_RoleMappings_PrincipalId",
          table: "RoleMappings",
          column: "PrincipalId");

      migrationBuilder.CreateIndex(
          name: "IX_RoleMappings_RoleId_PrincipalId",
          table: "RoleMappings",
          columns: RoleMappingsRoleIdPrincipalId,
          unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
      migrationBuilder.DropTable(
          name: "RoleMappings");
    }
  }
}