using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;
using Sigil.Domain.Ingestion;

#nullable disable

namespace Sigil.Infrastructure.Migrations;

/// <inheritdoc />
internal partial class AddBuildUploads : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_SourceMaps_ReleaseId_MinifiedFilePath",
            table: "SourceMaps");

        migrationBuilder.AlterColumn<int>(
            name: "ReleaseId",
            table: "SourceMaps",
            type: "integer",
            nullable: true,
            oldClrType: typeof(int),
            oldType: "integer");

        migrationBuilder.AddColumn<Guid>(
            name: "DebugId",
            table: "SourceMaps",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "ProjectId",
            table: "SourceMaps",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.Sql(
            """
            UPDATE "SourceMaps" s SET "ProjectId" = r."ProjectId" FROM "Releases" r WHERE r."Id" = s."ReleaseId"
            """);

        migrationBuilder.AddColumn<bool>(
            name: "AwaitsFirstEvent",
            table: "Releases",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<List<MissingSymbol>>(
            name: "MissingSymbols",
            table: "Events",
            type: "jsonb",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "UploadChunks",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                ProjectId = table.Column<int>(type: "integer", nullable: false),
                Checksum = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_UploadChunks", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "UploadTokens",
            columns: table => new
            {
                Id = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                ProjectId = table.Column<int>(type: "integer", nullable: false),
                Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                TokenHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                LastUsedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_UploadTokens", x => x.Id);
                table.ForeignKey(
                    name: "FK_UploadTokens_Projects_ProjectId",
                    column: x => x.ProjectId,
                    principalTable: "Projects",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_SourceMaps_ProjectId_DebugId",
            table: "SourceMaps",
            columns: new[] { "ProjectId", "DebugId" },
            unique: true,
            filter: "\"DebugId\" IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_SourceMaps_ReleaseId_MinifiedFilePath",
            table: "SourceMaps",
            columns: new[] { "ReleaseId", "MinifiedFilePath" },
            unique: true,
            filter: "\"DebugId\" IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_UploadChunks_CreatedAt",
            table: "UploadChunks",
            column: "CreatedAt");

        migrationBuilder.CreateIndex(
            name: "IX_UploadChunks_ProjectId_Checksum",
            table: "UploadChunks",
            columns: new[] { "ProjectId", "Checksum" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_UploadTokens_ProjectId",
            table: "UploadTokens",
            column: "ProjectId");

        migrationBuilder.CreateIndex(
            name: "IX_UploadTokens_TokenHash",
            table: "UploadTokens",
            column: "TokenHash",
            unique: true);

        migrationBuilder.AddForeignKey(
            name: "FK_SourceMaps_Projects_ProjectId",
            table: "SourceMaps",
            column: "ProjectId",
            principalTable: "Projects",
            principalColumn: "Id",
            onDelete: ReferentialAction.Cascade);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Earlier versions cannot hold these
        migrationBuilder.Sql(
            """
            DELETE FROM "SourceMaps" WHERE "DebugId" IS NOT NULL
            """);

        migrationBuilder.DropForeignKey(
            name: "FK_SourceMaps_Projects_ProjectId",
            table: "SourceMaps");

        migrationBuilder.DropTable(
            name: "UploadChunks");

        migrationBuilder.DropTable(
            name: "UploadTokens");

        migrationBuilder.DropIndex(
            name: "IX_SourceMaps_ProjectId_DebugId",
            table: "SourceMaps");

        migrationBuilder.DropIndex(
            name: "IX_SourceMaps_ReleaseId_MinifiedFilePath",
            table: "SourceMaps");

        migrationBuilder.DropColumn(
            name: "DebugId",
            table: "SourceMaps");

        migrationBuilder.DropColumn(
            name: "ProjectId",
            table: "SourceMaps");

        migrationBuilder.DropColumn(
            name: "AwaitsFirstEvent",
            table: "Releases");

        migrationBuilder.DropColumn(
            name: "MissingSymbols",
            table: "Events");

        migrationBuilder.AlterColumn<int>(
            name: "ReleaseId",
            table: "SourceMaps",
            type: "integer",
            nullable: false,
            defaultValue: 0,
            oldClrType: typeof(int),
            oldType: "integer",
            oldNullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_SourceMaps_ReleaseId_MinifiedFilePath",
            table: "SourceMaps",
            columns: new[] { "ReleaseId", "MinifiedFilePath" },
            unique: true);
    }
}
