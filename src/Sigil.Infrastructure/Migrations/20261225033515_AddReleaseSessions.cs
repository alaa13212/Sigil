using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sigil.Infrastructure.Migrations;

/// <inheritdoc />
internal partial class AddReleaseSessions : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "ReleaseSessions",
            columns: table => new
            {
                ReleaseId = table.Column<int>(type: "integer", nullable: false),
                Environment = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                Hour = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                Started = table.Column<long>(type: "bigint", nullable: false),
                Crashed = table.Column<long>(type: "bigint", nullable: false),
                Unhandled = table.Column<long>(type: "bigint", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ReleaseSessions", x => new { x.ReleaseId, x.Environment, x.Hour });
                table.ForeignKey(
                    name: "FK_ReleaseSessions_Releases_ReleaseId",
                    column: x => x.ReleaseId,
                    principalTable: "Releases",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "ReleaseUsers",
            columns: table => new
            {
                ReleaseId = table.Column<int>(type: "integer", nullable: false),
                Environment = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                UserHash = table.Column<long>(type: "bigint", nullable: false),
                LastSeenAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                Crashed = table.Column<bool>(type: "boolean", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_ReleaseUsers", x => new { x.ReleaseId, x.Environment, x.UserHash });
                table.ForeignKey(
                    name: "FK_ReleaseUsers_Releases_ReleaseId",
                    column: x => x.ReleaseId,
                    principalTable: "Releases",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "ReleaseSessions");

        migrationBuilder.DropTable(
            name: "ReleaseUsers");
    }
}
