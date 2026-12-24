using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sigil.Infrastructure.Migrations
{
    /// <inheritdoc />
    internal partial class ScopeReleasesAndEventUsersToProject : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Events_EventUsers_UserId",
                table: "Events");

            migrationBuilder.DropIndex(
                name: "IX_Releases_ProjectId",
                table: "Releases");

            migrationBuilder.DropIndex(
                name: "IX_Releases_RawName",
                table: "Releases");

            migrationBuilder.DropPrimaryKey(
                name: "PK_EventUsers",
                table: "EventUsers");

            migrationBuilder.DropIndex(
                name: "IX_EventUsers_UniqueIdentifier",
                table: "EventUsers");

            migrationBuilder.DropIndex(
                name: "IX_Events_UserId",
                table: "Events");

            migrationBuilder.AddColumn<int>(
                name: "ProjectId",
                table: "EventUsers",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            // Before the rows are split, as that reads the projects of every user from here
            migrationBuilder.CreateIndex(
                name: "IX_Events_ProjectId_UserId",
                table: "Events",
                columns: new[] { "ProjectId", "UserId" });

            // One row per project whose events name the user. Which project told what about a user is not
            // recorded, so a user of several projects keeps only what identifies them, which each of these
            // projects sent itself. The next event with more details adds them again.
            migrationBuilder.Sql(
                """
                WITH uses AS (
                    SELECT DISTINCT "ProjectId", "UserId" FROM "Events" WHERE "UserId" IS NOT NULL
                ), shared AS (
                    SELECT "UserId" FROM uses GROUP BY "UserId" HAVING count(*) > 1
                )
                INSERT INTO "EventUsers" ("ProjectId", "UniqueIdentifier", "Identifier", "Email", "Username", "IpAddress", "Data")
                SELECT uses."ProjectId", u."UniqueIdentifier",
                       u."Identifier",
                       CASE WHEN shared."UserId" IS NULL OR NULLIF(u."Identifier", '') IS NULL THEN u."Email" END,
                       CASE WHEN shared."UserId" IS NULL OR COALESCE(NULLIF(u."Identifier", ''), NULLIF(u."Email", '')) IS NULL THEN u."Username" END,
                       CASE WHEN shared."UserId" IS NULL OR COALESCE(NULLIF(u."Identifier", ''), NULLIF(u."Email", ''), NULLIF(u."Username", '')) IS NULL THEN u."IpAddress" END,
                       CASE WHEN shared."UserId" IS NULL THEN u."Data" END
                FROM uses
                JOIN "EventUsers" u ON u."UniqueIdentifier" = uses."UserId" AND u."ProjectId" = 0
                LEFT JOIN shared ON shared."UserId" = uses."UserId";

                DELETE FROM "EventUsers" WHERE "ProjectId" = 0;
                ALTER TABLE "EventUsers" ALTER COLUMN "ProjectId" DROP DEFAULT;
                """);

            migrationBuilder.AddPrimaryKey(
                name: "PK_EventUsers",
                table: "EventUsers",
                columns: new[] { "ProjectId", "UniqueIdentifier" });

            migrationBuilder.CreateIndex(
                name: "IX_Releases_ProjectId_RawName",
                table: "Releases",
                columns: new[] { "ProjectId", "RawName" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Events_EventUsers_ProjectId_UserId",
                table: "Events",
                columns: new[] { "ProjectId", "UserId" },
                principalTable: "EventUsers",
                principalColumns: new[] { "ProjectId", "UniqueIdentifier" });

            migrationBuilder.AddForeignKey(
                name: "FK_EventUsers_Projects_ProjectId",
                table: "EventUsers",
                column: "ProjectId",
                principalTable: "Projects",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Events_EventUsers_ProjectId_UserId",
                table: "Events");

            migrationBuilder.DropForeignKey(
                name: "FK_EventUsers_Projects_ProjectId",
                table: "EventUsers");

            migrationBuilder.DropIndex(
                name: "IX_Releases_ProjectId_RawName",
                table: "Releases");

            migrationBuilder.DropPrimaryKey(
                name: "PK_EventUsers",
                table: "EventUsers");

            migrationBuilder.DropIndex(
                name: "IX_Events_ProjectId_UserId",
                table: "Events");

            // The older version knows each user once
            migrationBuilder.Sql(
                """
                DELETE FROM "EventUsers" u USING "EventUsers" first
                WHERE first."UniqueIdentifier" = u."UniqueIdentifier" AND first."ProjectId" < u."ProjectId";
                """);

            migrationBuilder.DropColumn(
                name: "ProjectId",
                table: "EventUsers");

            migrationBuilder.AddPrimaryKey(
                name: "PK_EventUsers",
                table: "EventUsers",
                column: "UniqueIdentifier");

            migrationBuilder.CreateIndex(
                name: "IX_Releases_ProjectId",
                table: "Releases",
                column: "ProjectId");

            // Fails when two projects have the same release by now, which the older version cannot store
            migrationBuilder.CreateIndex(
                name: "IX_Releases_RawName",
                table: "Releases",
                column: "RawName",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_EventUsers_UniqueIdentifier",
                table: "EventUsers",
                column: "UniqueIdentifier",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Events_UserId",
                table: "Events",
                column: "UserId");

            migrationBuilder.AddForeignKey(
                name: "FK_Events_EventUsers_UserId",
                table: "Events",
                column: "UserId",
                principalTable: "EventUsers",
                principalColumn: "UniqueIdentifier");
        }
    }
}
