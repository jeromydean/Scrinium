using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Scrinium.Infrastructure.Persistence.Migrations
{
  /// <inheritdoc />
  public partial class Principals : Migration
  {
    private static readonly string[] PrincipalsKindIssuerExternalId = ["Kind", "Issuer", "ExternalId"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
      migrationBuilder.DropTable(
          name: "Users");

      // The names stored before can't become principal ids (no data is kept in development), and PostgreSQL
      // needs a USING clause (and no old default) to change varchar to uuid: every row gets the empty id.
      migrationBuilder.Sql("""
        ALTER TABLE "Sheets" ALTER COLUMN "UploadedBy" DROP DEFAULT, ALTER COLUMN "UploadedBy" TYPE uuid USING '00000000-0000-0000-0000-000000000000'::uuid;
        ALTER TABLE "IngestionJobs" ALTER COLUMN "UploadedBy" DROP DEFAULT, ALTER COLUMN "UploadedBy" TYPE uuid USING '00000000-0000-0000-0000-000000000000'::uuid;
        ALTER TABLE "Bundles" ALTER COLUMN "CreatedBy" DROP DEFAULT, ALTER COLUMN "CreatedBy" TYPE uuid USING '00000000-0000-0000-0000-000000000000'::uuid;
        """);

      migrationBuilder.CreateTable(
          name: "Principals",
          columns: table => new
          {
            Id = table.Column<Guid>(type: "uuid", nullable: false),
            Kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
            Issuer = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
            ExternalId = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
            DisplayName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
            Email = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: true),
            CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
            LastSeenAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
          },
          constraints: table =>
          {
            table.PrimaryKey("PK_Principals", x => x.Id);
          });

      migrationBuilder.CreateTable(
          name: "Memberships",
          columns: table => new
          {
            PrincipalId = table.Column<Guid>(type: "uuid", nullable: false),
            GroupId = table.Column<Guid>(type: "uuid", nullable: false),
            Source = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
            UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
          },
          constraints: table =>
          {
            table.PrimaryKey("PK_Memberships", x => new { x.PrincipalId, x.GroupId });
            table.ForeignKey(
                      name: "FK_Memberships_Principals_GroupId",
                      column: x => x.GroupId,
                      principalTable: "Principals",
                      principalColumn: "Id",
                      onDelete: ReferentialAction.Cascade);
            table.ForeignKey(
                      name: "FK_Memberships_Principals_PrincipalId",
                      column: x => x.PrincipalId,
                      principalTable: "Principals",
                      principalColumn: "Id",
                      onDelete: ReferentialAction.Cascade);
          });

      migrationBuilder.CreateIndex(
          name: "IX_Memberships_GroupId",
          table: "Memberships",
          column: "GroupId");

      migrationBuilder.CreateIndex(
          name: "IX_Principals_Kind_Issuer_ExternalId",
          table: "Principals",
          columns: PrincipalsKindIssuerExternalId,
          unique: true)
          .Annotation("Npgsql:NullsDistinct", false);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
      migrationBuilder.DropTable(
          name: "Memberships");

      migrationBuilder.DropTable(
          name: "Principals");

      migrationBuilder.AlterColumn<string>(
          name: "UploadedBy",
          table: "Sheets",
          type: "character varying(255)",
          maxLength: 255,
          nullable: false,
          oldClrType: typeof(Guid),
          oldType: "uuid");

      migrationBuilder.AlterColumn<string>(
          name: "UploadedBy",
          table: "IngestionJobs",
          type: "character varying(255)",
          maxLength: 255,
          nullable: false,
          oldClrType: typeof(Guid),
          oldType: "uuid");

      migrationBuilder.AlterColumn<string>(
          name: "CreatedBy",
          table: "Bundles",
          type: "character varying(255)",
          maxLength: 255,
          nullable: false,
          oldClrType: typeof(Guid),
          oldType: "uuid");

      migrationBuilder.CreateTable(
          name: "Users",
          columns: table => new
          {
            Id = table.Column<Guid>(type: "uuid", nullable: false),
            Email = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
            Username = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
          },
          constraints: table =>
          {
            table.PrimaryKey("PK_Users", x => x.Id);
          });
    }
  }
}