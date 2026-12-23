using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Scrinium.Infrastructure.Persistence.Migrations
{
  /// <inheritdoc />
  public partial class UploadTimeline : Migration
  {
    private static readonly string[] IngestionJobsUploadedByCreatedAt = ["UploadedBy", "CreatedAt"];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
      migrationBuilder.AddColumn<string>(
          name: "FailedStage",
          table: "IngestionJobs",
          type: "character varying(20)",
          maxLength: 20,
          nullable: true);

      migrationBuilder.AddColumn<int>(
          name: "ProgressDone",
          table: "IngestionJobs",
          type: "integer",
          nullable: true);

      migrationBuilder.AddColumn<int>(
          name: "ProgressTotal",
          table: "IngestionJobs",
          type: "integer",
          nullable: true);

      migrationBuilder.CreateTable(
          name: "IngestionJobEvents",
          columns: table => new
          {
            Id = table.Column<long>(type: "bigint", nullable: false)
                  .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
            JobId = table.Column<Guid>(type: "uuid", nullable: false),
            At = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
            Kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
            Stage = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
            Detail = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true)
          },
          constraints: table =>
          {
            table.PrimaryKey("PK_IngestionJobEvents", x => x.Id);
            table.ForeignKey(
                      name: "FK_IngestionJobEvents_IngestionJobs_JobId",
                      column: x => x.JobId,
                      principalTable: "IngestionJobs",
                      principalColumn: "Id",
                      onDelete: ReferentialAction.Cascade);
          });

      migrationBuilder.CreateIndex(
          name: "IX_IngestionJobs_CreatedAt",
          table: "IngestionJobs",
          column: "CreatedAt");

      migrationBuilder.CreateIndex(
          name: "IX_IngestionJobs_UploadedBy_CreatedAt",
          table: "IngestionJobs",
          columns: IngestionJobsUploadedByCreatedAt);

      migrationBuilder.CreateIndex(
          name: "IX_IngestionJobEvents_JobId",
          table: "IngestionJobEvents",
          column: "JobId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
      migrationBuilder.DropTable(
          name: "IngestionJobEvents");

      migrationBuilder.DropIndex(
          name: "IX_IngestionJobs_CreatedAt",
          table: "IngestionJobs");

      migrationBuilder.DropIndex(
          name: "IX_IngestionJobs_UploadedBy_CreatedAt",
          table: "IngestionJobs");

      migrationBuilder.DropColumn(
          name: "FailedStage",
          table: "IngestionJobs");

      migrationBuilder.DropColumn(
          name: "ProgressDone",
          table: "IngestionJobs");

      migrationBuilder.DropColumn(
          name: "ProgressTotal",
          table: "IngestionJobs");
    }
  }
}