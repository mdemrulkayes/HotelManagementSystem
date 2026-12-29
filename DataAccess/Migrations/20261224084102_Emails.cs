using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataAccess.Migrations;

/// <inheritdoc />
public partial class _20261224084102_Emails : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "EmailMessages",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                BookingId = table.Column<int>(type: "int", nullable: false),
                Kind = table.Column<byte>(type: "tinyint", nullable: false),
                Status = table.Column<byte>(type: "tinyint", nullable: false),
                Tries = table.Column<int>(type: "int", nullable: false, defaultValue: 0),
                NextTryUtc = table.Column<DateTime>(type: "datetime2", nullable: true),
                LastError = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                CreatedUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                SentUtc = table.Column<DateTime>(type: "datetime2", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_EmailMessages", x => x.Id);
                table.CheckConstraint("CK_EmailMessages_Kind", "[Kind] BETWEEN 1 AND 2");
                table.CheckConstraint("CK_EmailMessages_Status", "[Status] BETWEEN 1 AND 5");
                table.CheckConstraint("CK_EmailMessages_Tries", "[Tries] >= 0");
                table.ForeignKey(
                    name: "FK_EmailMessages_Bookings_BookingId",
                    column: x => x.BookingId,
                    principalTable: "Bookings",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_EmailMessages_BookingId_Kind",
            table: "EmailMessages",
            columns: new[] { "BookingId", "Kind" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_EmailMessages_Status_NextTryUtc",
            table: "EmailMessages",
            columns: new[] { "Status", "NextTryUtc" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "EmailMessages");
    }
}
