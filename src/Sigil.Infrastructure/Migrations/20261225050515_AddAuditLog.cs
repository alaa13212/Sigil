using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;
using Sigil.Domain.Entities;

#nullable disable

namespace Sigil.Infrastructure.Migrations;

/// <inheritdoc />
internal partial class AddAuditLog : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "AuditLog",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                Timestamp = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                UserId = table.Column<Guid>(type: "uuid", nullable: true),
                UserName = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                Action = table.Column<int>(type: "integer", nullable: false),
                Subject = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                SubjectName = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                ProjectId = table.Column<int>(type: "integer", nullable: true),
                ProjectName = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                Changes = table.Column<List<AuditChange>>(type: "jsonb", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AuditLog", x => x.Id);
                table.ForeignKey(
                    name: "FK_AuditLog_Users_UserId",
                    column: x => x.UserId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.SetNull);
            });

        migrationBuilder.CreateIndex(
            name: "IX_AuditLog_ProjectId_Timestamp",
            table: "AuditLog",
            columns: new[] { "ProjectId", "Timestamp" });

        migrationBuilder.CreateIndex(
            name: "IX_AuditLog_Timestamp",
            table: "AuditLog",
            column: "Timestamp");

        migrationBuilder.CreateIndex(
            name: "IX_AuditLog_UserId",
            table: "AuditLog",
            column: "UserId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "AuditLog");
    }
}
