using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Sigil.Infrastructure.Migrations;

/// <inheritdoc />
internal partial class AddDebugFiles : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "DebugFiles",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                ProjectId = table.Column<int>(type: "integer", nullable: false),
                DebugId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                Kind = table.Column<int>(type: "integer", nullable: false),
                Name = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                Size = table.Column<long>(type: "bigint", nullable: false),
                StoredSize = table.Column<long>(type: "bigint", nullable: false),
                Checksum = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                StorageKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                UploadedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_DebugFiles", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_DebugFiles_ProjectId_Checksum_DebugId",
            table: "DebugFiles",
            columns: new[] { "ProjectId", "Checksum", "DebugId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_DebugFiles_ProjectId_DebugId",
            table: "DebugFiles",
            columns: new[] { "ProjectId", "DebugId" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "DebugFiles");
    }
}
