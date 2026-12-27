using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sigil.Infrastructure.Migrations;

/// <inheritdoc />
internal partial class ShareSourceMapsBetweenReleases : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_SourceMaps_ProjectId_DebugId",
            table: "SourceMaps");

        migrationBuilder.CreateIndex(
            name: "IX_SourceMaps_ProjectId_DebugId_ReleaseId",
            table: "SourceMaps",
            columns: new[] { "ProjectId", "DebugId", "ReleaseId" },
            unique: true,
            filter: "\"DebugId\" IS NOT NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_SourceMaps_ProjectId_DebugId_ReleaseId",
            table: "SourceMaps");

        migrationBuilder.CreateIndex(
            name: "IX_SourceMaps_ProjectId_DebugId",
            table: "SourceMaps",
            columns: new[] { "ProjectId", "DebugId" },
            unique: true,
            filter: "\"DebugId\" IS NOT NULL");
    }
}
