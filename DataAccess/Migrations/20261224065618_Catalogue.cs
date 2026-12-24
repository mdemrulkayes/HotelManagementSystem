using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataAccess.Migrations;

/// <inheritdoc />
public partial class _20261224065618_Catalogue : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.RenameColumn(
            name: "RoomImageUrl",
            table: "HotelRoomImages",
            newName: "LegacyUrl");

        migrationBuilder.AddColumn<int>(
            name: "HotelId",
            table: "HotelRooms",
            type: "int",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "NormalizedName",
            table: "HotelRooms",
            type: "nvarchar(230)",
            maxLength: 230,
            nullable: false,
            defaultValue: "");

        migrationBuilder.AddColumn<int>(
            name: "RoomTypeId",
            table: "HotelRooms",
            type: "int",
            nullable: true);

        migrationBuilder.AddColumn<byte[]>(
            name: "RowVersion",
            table: "HotelRooms",
            type: "rowversion",
            rowVersion: true,
            nullable: false,
            defaultValue: new byte[0]);

        migrationBuilder.AddColumn<string>(
            name: "FileName",
            table: "HotelRoomImages",
            type: "nvarchar(260)",
            maxLength: 260,
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "SortOrder",
            table: "HotelRoomImages",
            type: "int",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.CreateTable(
            name: "Amenities",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                NormalizedName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Amenities", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "Hotels",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                NormalizedName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                Address = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                TimeZoneId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                TaxPercent = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false),
                CancellationWindowDays = table.Column<int>(type: "int", nullable: false, defaultValue: 2),
                IsActive = table.Column<bool>(type: "bit", nullable: false, defaultValue: true),
                RowVersion = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_Hotels", x => x.Id);
                table.CheckConstraint("CK_Hotels_CancellationWindowDays", "[CancellationWindowDays] BETWEEN 0 AND 365");
                table.CheckConstraint("CK_Hotels_TaxPercent", "[TaxPercent] BETWEEN 0 AND 100");
            });

        migrationBuilder.CreateTable(
            name: "RoomTypes",
            columns: table => new
            {
                Id = table.Column<int>(type: "int", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                Name = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                NormalizedName = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RoomTypes", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "RoomAmenities",
            columns: table => new
            {
                RoomId = table.Column<int>(type: "int", nullable: false),
                AmenityId = table.Column<int>(type: "int", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RoomAmenities", x => new { x.RoomId, x.AmenityId });
                table.ForeignKey(
                    name: "FK_RoomAmenities_Amenities_AmenityId",
                    column: x => x.AmenityId,
                    principalTable: "Amenities",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_RoomAmenities_HotelRooms_RoomId",
                    column: x => x.RoomId,
                    principalTable: "HotelRooms",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        // Backfill (DM-8, architecture 3.4). It runs before the columns become required and before the unique
        // index exists. With no room there is nothing to give a hotel, and no hotel is created.
        migrationBuilder.Sql(
            """
            IF EXISTS (SELECT 1 FROM dbo.HotelRooms)
            BEGIN
                INSERT dbo.Hotels (Name, NormalizedName, Address, TimeZoneId, TaxPercent)
                VALUES (N'Default hotel', N'DEFAULT HOTEL', N'', N'Etc/UTC', 0);
                INSERT dbo.RoomTypes (Name, NormalizedName) VALUES (N'Standard', N'STANDARD');
            END
            """);

        // Every room, deleted ones included. TRIM removes spaces and line breaks; the name itself is not changed.
        migrationBuilder.Sql(
            """
            UPDATE dbo.HotelRooms
            SET HotelId = (SELECT MIN(Id) FROM dbo.Hotels),
                RoomTypeId = (SELECT MIN(Id) FROM dbo.RoomTypes),
                NormalizedName = LEFT(UPPER(TRIM(CHAR(9) + CHAR(10) + CHAR(13) + CHAR(32) FROM Name)), 200);
            """);

        // Live rooms that now share a value: the later ones get #{Id}. A second and third pass only matter when a
        // name already looks like a suffixed one.
        migrationBuilder.Sql(
            """
            DECLARE @pass int = 0;
            WHILE @pass < 3
            BEGIN
                ;WITH numbered AS (
                    SELECT Id, ROW_NUMBER() OVER (PARTITION BY HotelId, NormalizedName ORDER BY Id) AS Position
                    FROM dbo.HotelRooms
                    WHERE IsDeleted = 0)
                UPDATE room
                SET NormalizedName = room.NormalizedName + N'#' + CAST(room.Id AS nvarchar(11))
                FROM dbo.HotelRooms AS room
                JOIN numbered ON numbered.Id = room.Id
                WHERE numbered.Position > 1;
                IF @@ROWCOUNT = 0 BREAK;
                SET @pass += 1;
            END
            """);

        // The file name is the part after the last / or \. Null for a null, empty, slash-ending or over-long address.
        migrationBuilder.Sql(
            """
            UPDATE image
            SET FileName = CASE WHEN LEN(part.Value) BETWEEN 1 AND 260 THEN part.Value END
            FROM dbo.HotelRoomImages AS image
            CROSS APPLY (SELECT REPLACE(image.LegacyUrl, N'\', N'/') AS Value) AS slashed
            CROSS APPLY (SELECT RIGHT(slashed.Value, CHARINDEX(N'/', REVERSE(slashed.Value) + N'/') - 1) AS Value) AS part;

            WITH numbered AS (
                SELECT Id, ROW_NUMBER() OVER (PARTITION BY RoomId ORDER BY Id) - 1 AS Position
                FROM dbo.HotelRoomImages)
            UPDATE image
            SET SortOrder = numbered.Position
            FROM dbo.HotelRoomImages AS image
            JOIN numbered ON numbered.Id = image.Id;
            """);

        migrationBuilder.AlterColumn<int>(
            name: "HotelId",
            table: "HotelRooms",
            type: "int",
            nullable: false,
            oldClrType: typeof(int),
            oldType: "int",
            oldNullable: true);

        migrationBuilder.AlterColumn<int>(
            name: "RoomTypeId",
            table: "HotelRooms",
            type: "int",
            nullable: false,
            oldClrType: typeof(int),
            oldType: "int",
            oldNullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_HotelRooms_HotelId_NormalizedName",
            table: "HotelRooms",
            columns: new[] { "HotelId", "NormalizedName" },
            unique: true,
            filter: "[IsDeleted] = 0");

        migrationBuilder.CreateIndex(
            name: "IX_HotelRooms_RoomTypeId",
            table: "HotelRooms",
            column: "RoomTypeId");

        migrationBuilder.CreateIndex(
            name: "IX_Amenities_NormalizedName",
            table: "Amenities",
            column: "NormalizedName",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_Hotels_NormalizedName",
            table: "Hotels",
            column: "NormalizedName",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_RoomAmenities_AmenityId",
            table: "RoomAmenities",
            column: "AmenityId");

        migrationBuilder.CreateIndex(
            name: "IX_RoomTypes_NormalizedName",
            table: "RoomTypes",
            column: "NormalizedName",
            unique: true);

        migrationBuilder.AddForeignKey(
            name: "FK_HotelRooms_Hotels_HotelId",
            table: "HotelRooms",
            column: "HotelId",
            principalTable: "Hotels",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_HotelRooms_RoomTypes_RoomTypeId",
            table: "HotelRooms",
            column: "RoomTypeId",
            principalTable: "RoomTypes",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_HotelRooms_Hotels_HotelId",
            table: "HotelRooms");

        migrationBuilder.DropForeignKey(
            name: "FK_HotelRooms_RoomTypes_RoomTypeId",
            table: "HotelRooms");

        migrationBuilder.DropTable(
            name: "Hotels");

        migrationBuilder.DropTable(
            name: "RoomAmenities");

        migrationBuilder.DropTable(
            name: "RoomTypes");

        migrationBuilder.DropTable(
            name: "Amenities");

        migrationBuilder.DropIndex(
            name: "IX_HotelRooms_HotelId_NormalizedName",
            table: "HotelRooms");

        migrationBuilder.DropIndex(
            name: "IX_HotelRooms_RoomTypeId",
            table: "HotelRooms");

        migrationBuilder.DropColumn(
            name: "HotelId",
            table: "HotelRooms");

        migrationBuilder.DropColumn(
            name: "NormalizedName",
            table: "HotelRooms");

        migrationBuilder.DropColumn(
            name: "RoomTypeId",
            table: "HotelRooms");

        migrationBuilder.DropColumn(
            name: "RowVersion",
            table: "HotelRooms");

        migrationBuilder.DropColumn(
            name: "FileName",
            table: "HotelRoomImages");

        migrationBuilder.DropColumn(
            name: "SortOrder",
            table: "HotelRoomImages");

        migrationBuilder.RenameColumn(
            name: "LegacyUrl",
            table: "HotelRoomImages",
            newName: "RoomImageUrl");
    }
}
