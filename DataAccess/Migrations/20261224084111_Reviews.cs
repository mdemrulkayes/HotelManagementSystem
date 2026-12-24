using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataAccess.Migrations;

/// <inheritdoc />
public partial class _20261224084111_Reviews : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "Reviews",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                BookingId = table.Column<int>(type: "int", nullable: false),
                RoomId = table.Column<int>(type: "int", nullable: false),
                Stars = table.Column<int>(type: "int", nullable: false),
                Text = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                FirstName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                CreatedUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                IsHidden = table.Column<bool>(type: "bit", nullable: false, defaultValue: false),
                HiddenByUserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Reviews", x => x.Id);
                table.CheckConstraint("CK_Reviews_FirstName", "LEN([FirstName]) >= 1");
                table.CheckConstraint("CK_Reviews_Stars", "[Stars] BETWEEN 1 AND 5");
                table.CheckConstraint("CK_Reviews_Text", "LEN([Text]) >= 1");
                table.ForeignKey(
                    name: "FK_Reviews_Bookings_BookingId",
                    column: x => x.BookingId,
                    principalTable: "Bookings",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Reviews_HotelRooms_RoomId",
                    column: x => x.RoomId,
                    principalTable: "HotelRooms",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_Reviews_Users_HiddenByUserId",
                    column: x => x.HiddenByUserId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Reviews_BookingId",
            table: "Reviews",
            column: "BookingId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Reviews_HiddenByUserId",
            table: "Reviews",
            column: "HiddenByUserId",
            filter: "[HiddenByUserId] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_Reviews_RoomId_IsHidden_CreatedUtc",
            table: "Reviews",
            columns: new[] { "RoomId", "IsHidden", "CreatedUtc" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "Reviews");
    }
}
