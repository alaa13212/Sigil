using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sigil.Infrastructure.Migrations;

/// <inheritdoc />
internal partial class RemoveAssigneesAndComments : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Assigned, Unassigned and Commented, which nothing can name any more
        migrationBuilder.Sql("""DELETE FROM "IssueActivities" WHERE "Action" IN (4, 5, 6);""");

        migrationBuilder.DropForeignKey(
            name: "FK_Issues_Users_AssignedToId",
            table: "Issues");

        migrationBuilder.DropIndex(
            name: "IX_Issues_AssignedToId",
            table: "Issues");

        migrationBuilder.DropColumn(
            name: "AssignedToId",
            table: "Issues");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "AssignedToId",
            table: "Issues",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_Issues_AssignedToId",
            table: "Issues",
            column: "AssignedToId");

        migrationBuilder.AddForeignKey(
            name: "FK_Issues_Users_AssignedToId",
            table: "Issues",
            column: "AssignedToId",
            principalTable: "Users",
            principalColumn: "Id");
    }
}
