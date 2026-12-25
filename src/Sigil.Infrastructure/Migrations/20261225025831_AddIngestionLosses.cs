using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sigil.Infrastructure.Migrations;

/// <inheritdoc />
internal partial class AddIngestionLosses : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "IngestionLosses",
            columns: table => new
            {
                ProjectId = table.Column<int>(type: "integer", nullable: false),
                Hour = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                Reason = table.Column<int>(type: "integer", nullable: false),
                Count = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_IngestionLosses", x => new { x.ProjectId, x.Hour, x.Reason });
                table.ForeignKey(
                    name: "FK_IngestionLosses_Projects_ProjectId",
                    column: x => x.ProjectId,
                    principalTable: "Projects",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "IngestionLosses");
    }
}
