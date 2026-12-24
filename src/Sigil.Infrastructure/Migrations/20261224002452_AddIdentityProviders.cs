using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sigil.Infrastructure.Migrations
{
    /// <inheritdoc />
    internal partial class AddIdentityProviders : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "IdentityProviderConnectionId",
                table: "TeamMemberships",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "IdentityProviderConnections",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    DisplayName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    ProviderType = table.Column<int>(type: "integer", nullable: false),
                    EntityId = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    MetadataUrl = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    MetadataXml = table.Column<string>(type: "text", nullable: true),
                    Issuer = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    ClientId = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    EncryptedClientSecret = table.Column<string>(type: "text", nullable: true),
                    Scopes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    RefreshedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    RefreshError = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    IsEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    EmailClaimType = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    NameClaimType = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    GroupsClaimType = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    DefaultTeamName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IdentityProviderConnections", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "IdentityProviderGroupMappings",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    IdentityProviderConnectionId = table.Column<Guid>(type: "uuid", nullable: false),
                    GroupName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    TeamName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Role = table.Column<int>(type: "integer", nullable: false),
                    GrantsGlobalAdmin = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IdentityProviderGroupMappings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_IdentityProviderGroupMappings_IdentityProviderConnections_I~",
                        column: x => x.IdentityProviderConnectionId,
                        principalTable: "IdentityProviderConnections",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "IdentityProviderLinks",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ConnectionId = table.Column<Guid>(type: "uuid", nullable: true),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    Subject = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    AdminConnectionId = table.Column<Guid>(type: "uuid", nullable: true),
                    Groups = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IdentityProviderLinks", x => x.UserId);
                    table.ForeignKey(
                        name: "FK_IdentityProviderLinks_IdentityProviderConnections_Connectio~",
                        column: x => x.ConnectionId,
                        principalTable: "IdentityProviderConnections",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_IdentityProviderLinks_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TeamMemberships_IdentityProviderConnectionId",
                table: "TeamMemberships",
                column: "IdentityProviderConnectionId");

            migrationBuilder.CreateIndex(
                name: "IX_IdentityProviderGroupMappings_IdentityProviderConnectionId",
                table: "IdentityProviderGroupMappings",
                column: "IdentityProviderConnectionId");

            migrationBuilder.CreateIndex(
                name: "IX_IdentityProviderLinks_ConnectionId",
                table: "IdentityProviderLinks",
                column: "ConnectionId");

            migrationBuilder.AddForeignKey(
                name: "FK_TeamMemberships_IdentityProviderConnections_IdentityProvide~",
                table: "TeamMemberships",
                column: "IdentityProviderConnectionId",
                principalTable: "IdentityProviderConnections",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_TeamMemberships_IdentityProviderConnections_IdentityProvide~",
                table: "TeamMemberships");

            migrationBuilder.DropTable(
                name: "IdentityProviderGroupMappings");

            migrationBuilder.DropTable(
                name: "IdentityProviderLinks");

            migrationBuilder.DropTable(
                name: "IdentityProviderConnections");

            migrationBuilder.DropIndex(
                name: "IX_TeamMemberships_IdentityProviderConnectionId",
                table: "TeamMemberships");

            migrationBuilder.DropColumn(
                name: "IdentityProviderConnectionId",
                table: "TeamMemberships");
        }
    }
}
