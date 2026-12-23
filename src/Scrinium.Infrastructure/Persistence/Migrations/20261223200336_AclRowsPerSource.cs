using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Scrinium.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AclRowsPerSource : Migration
    {
        private static readonly string[] AclsResourceIdPrincipalToken = ["ResourceId", "PrincipalToken"];
        private static readonly string[] AclsResourceIdPrincipalTokenSourceSourceRuleId = ["ResourceId", "PrincipalToken", "Source", "SourceRuleId"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Acls_ResourceId_PrincipalToken",
                table: "Acls");

            migrationBuilder.AddColumn<int>(
                name: "Kind",
                table: "Tags",
                type: "integer",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<Guid>(
                name: "SourceTagId",
                table: "Acls",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Acls_Direct",
                table: "Acls",
                columns: AclsResourceIdPrincipalToken,
                unique: true,
                filter: "\"SourceRuleId\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Acls_FromTag",
                table: "Acls",
                columns: AclsResourceIdPrincipalTokenSourceSourceRuleId,
                unique: true,
                filter: "\"SourceRuleId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Acls_SourceTagId",
                table: "Acls",
                column: "SourceTagId",
                filter: "\"SourceRuleId\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Acls_Direct",
                table: "Acls");

            migrationBuilder.DropIndex(
                name: "IX_Acls_FromTag",
                table: "Acls");

            migrationBuilder.DropIndex(
                name: "IX_Acls_SourceTagId",
                table: "Acls");

            migrationBuilder.DropColumn(
                name: "Kind",
                table: "Tags");

            migrationBuilder.DropColumn(
                name: "SourceTagId",
                table: "Acls");

            migrationBuilder.CreateIndex(
                name: "IX_Acls_ResourceId_PrincipalToken",
                table: "Acls",
                columns: AclsResourceIdPrincipalToken,
                unique: true);
        }
    }
}
