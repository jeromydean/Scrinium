using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Scrinium.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AccessTags : Migration
    {
        private static readonly string[] AccessTagDelegationsGroupTokenRight = ["GroupToken", "Right"];
        private static readonly string[] AccessTagGrantsTagIdGroupToken = ["TagId", "GroupToken"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AccessTagDelegations",
                columns: table => new
                {
                    TagId = table.Column<Guid>(type: "uuid", nullable: false),
                    GroupToken = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    Right = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AccessTagDelegations", x => new { x.TagId, x.GroupToken, x.Right });
                    table.ForeignKey(
                        name: "FK_AccessTagDelegations_Tags_TagId",
                        column: x => x.TagId,
                        principalTable: "Tags",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AccessTagGrants",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TagId = table.Column<Guid>(type: "uuid", nullable: false),
                    GroupToken = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    Level = table.Column<int>(type: "integer", nullable: false),
                    KeepReadAfterHandOff = table.Column<bool>(type: "boolean", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedBy = table.Column<Guid>(type: "uuid", nullable: false),
                    ChangedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ChangedBy = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AccessTagGrants", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AccessTagGrants_Tags_TagId",
                        column: x => x.TagId,
                        principalTable: "Tags",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AccessTagDelegations_GroupToken_Right",
                table: "AccessTagDelegations",
                columns: AccessTagDelegationsGroupTokenRight);

            migrationBuilder.CreateIndex(
                name: "IX_AccessTagGrants_TagId_GroupToken",
                table: "AccessTagGrants",
                columns: AccessTagGrantsTagIdGroupToken,
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AccessTagDelegations");

            migrationBuilder.DropTable(
                name: "AccessTagGrants");
        }
    }
}
