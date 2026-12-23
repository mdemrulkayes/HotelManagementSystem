using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataAccess.Migrations;

/// <inheritdoc />
public partial class _20261223005039_Net11Baseline : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "UpgradeRuns",
            columns: table => new
            {
                Step = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                CompletedUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                Report = table.Column<string>(type: "nvarchar(max)", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_UpgradeRuns", x => x.Step);
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "UpgradeRuns");
    }
}
