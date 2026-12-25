using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Sigil.Infrastructure.Migrations;

/// <inheritdoc />
internal partial class AddCronMonitors : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "MonitorId",
            table: "AlertHistory",
            type: "integer",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "CronMonitors",
            columns: table => new
            {
                Id = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                ProjectId = table.Column<int>(type: "integer", nullable: false),
                Slug = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Environment = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                ScheduleType = table.Column<int>(type: "integer", nullable: false),
                Schedule = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                TimeZone = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                MarginMinutes = table.Column<int>(type: "integer", nullable: false),
                MaxRuntimeMinutes = table.Column<int>(type: "integer", nullable: false),
                FailureThreshold = table.Column<int>(type: "integer", nullable: false),
                RecoveryThreshold = table.Column<int>(type: "integer", nullable: false),
                Status = table.Column<int>(type: "integer", nullable: false),
                FailuresInARow = table.Column<int>(type: "integer", nullable: false),
                SuccessesInARow = table.Column<int>(type: "integer", nullable: false),
                FailingSince = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                LastCheckInAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                NextExpectedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_CronMonitors", x => x.Id);
                table.ForeignKey(
                    name: "FK_CronMonitors_Projects_ProjectId",
                    column: x => x.ProjectId,
                    principalTable: "Projects",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "CronCheckIns",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                MonitorId = table.Column<int>(type: "integer", nullable: false),
                CheckInId = table.Column<Guid>(type: "uuid", nullable: true),
                Status = table.Column<int>(type: "integer", nullable: false),
                IsLate = table.Column<bool>(type: "boolean", nullable: false),
                ExpectedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                StartedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                FinishedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                DurationSeconds = table.Column<double>(type: "double precision", nullable: true),
                Release = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_CronCheckIns", x => x.Id);
                table.ForeignKey(
                    name: "FK_CronCheckIns_CronMonitors_MonitorId",
                    column: x => x.MonitorId,
                    principalTable: "CronMonitors",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_AlertHistory_MonitorId",
            table: "AlertHistory",
            column: "MonitorId");

        migrationBuilder.CreateIndex(
            name: "IX_CronCheckIns_MonitorId_CheckInId",
            table: "CronCheckIns",
            columns: new[] { "MonitorId", "CheckInId" });

        migrationBuilder.CreateIndex(
            name: "IX_CronCheckIns_MonitorId_StartedAt",
            table: "CronCheckIns",
            columns: new[] { "MonitorId", "StartedAt" });

        migrationBuilder.CreateIndex(
            name: "IX_CronCheckIns_Running",
            table: "CronCheckIns",
            column: "StartedAt",
            filter: "\"Status\" = 0");

        migrationBuilder.CreateIndex(
            name: "IX_CronMonitors_NextExpectedAt",
            table: "CronMonitors",
            column: "NextExpectedAt");

        migrationBuilder.CreateIndex(
            name: "IX_CronMonitors_ProjectId_Slug_Environment",
            table: "CronMonitors",
            columns: new[] { "ProjectId", "Slug", "Environment" },
            unique: true);

        migrationBuilder.AddForeignKey(
            name: "FK_AlertHistory_CronMonitors_MonitorId",
            table: "AlertHistory",
            column: "MonitorId",
            principalTable: "CronMonitors",
            principalColumn: "Id",
            onDelete: ReferentialAction.SetNull);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_AlertHistory_CronMonitors_MonitorId",
            table: "AlertHistory");

        migrationBuilder.DropTable(
            name: "CronCheckIns");

        migrationBuilder.DropTable(
            name: "CronMonitors");

        migrationBuilder.DropIndex(
            name: "IX_AlertHistory_MonitorId",
            table: "AlertHistory");

        migrationBuilder.DropColumn(
            name: "MonitorId",
            table: "AlertHistory");
    }
}
