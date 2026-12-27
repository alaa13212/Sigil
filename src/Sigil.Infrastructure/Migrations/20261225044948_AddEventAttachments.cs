using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Sigil.Infrastructure.Migrations;

/// <inheritdoc />
internal partial class AddEventAttachments : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "EventAttachments",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                ProjectId = table.Column<int>(type: "integer", nullable: false),
                EventId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                Name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                ContentType = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                Kind = table.Column<int>(type: "integer", nullable: false),
                Size = table.Column<long>(type: "bigint", nullable: false),
                StorageKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                ReceivedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_EventAttachments", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_EventAttachments_EventId",
            table: "EventAttachments",
            column: "EventId");

        migrationBuilder.CreateIndex(
            name: "IX_EventAttachments_ProjectId_ReceivedAt",
            table: "EventAttachments",
            columns: new[] { "ProjectId", "ReceivedAt" });

        migrationBuilder.CreateIndex(
            name: "IX_EventAttachments_ReceivedAt",
            table: "EventAttachments",
            column: "ReceivedAt");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "EventAttachments");
    }
}
