using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sigil.Infrastructure.Migrations;

/// <inheritdoc />
internal partial class AddAlertConditionsAndIgnoreUntil : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTime>(
            name: "IgnoredAt",
            table: "Issues",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "IgnoredUntil",
            table: "Issues",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "IgnoredUntilDailyEvents",
            table: "Issues",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "IgnoredUntilEvents",
            table: "Issues",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "IgnoredUntilUsers",
            table: "Issues",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "ChangePercent",
            table: "AlertRules",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<TimeSpan>(
            name: "ComparisonOffset",
            table: "AlertRules",
            type: "interval",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "Conditions",
            table: "AlertRules",
            type: "jsonb",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "IgnoredAt",
            table: "Issues");

        migrationBuilder.DropColumn(
            name: "IgnoredUntil",
            table: "Issues");

        migrationBuilder.DropColumn(
            name: "IgnoredUntilDailyEvents",
            table: "Issues");

        migrationBuilder.DropColumn(
            name: "IgnoredUntilEvents",
            table: "Issues");

        migrationBuilder.DropColumn(
            name: "IgnoredUntilUsers",
            table: "Issues");

        migrationBuilder.DropColumn(
            name: "ChangePercent",
            table: "AlertRules");

        migrationBuilder.DropColumn(
            name: "ComparisonOffset",
            table: "AlertRules");

        migrationBuilder.DropColumn(
            name: "Conditions",
            table: "AlertRules");
    }
}
