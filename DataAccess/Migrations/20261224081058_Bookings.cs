using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DataAccess.Migrations;

/// <summary>
/// Renames <c>RoomOrderDetails</c> to <c>Bookings</c> in place (architecture 3.1, 3.2). Written by hand from the
/// generated migration, which dropped the table and created a new one: every rename below is a rename, so no row and
/// no value is lost. Each existing row ends with <c>Status = 0</c> (Unmapped); the <c>bookings</c> upgrade step maps it,
/// because "today" depends on the hotel's time zone.
/// </summary>
public partial class _20261224081058_Bookings : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // 1. A total that does not fit decimal(18,2) would make the type change fail halfway or lose digits.
        //    Nothing has changed yet, so stop with a message the owner can act on.
        migrationBuilder.Sql(
            """
            IF EXISTS (SELECT 1 FROM dbo.RoomOrderDetails WHERE TotalCost >= 10000000000000000 OR TotalCost <= -10000000000000000)
                THROW 50010, N'An old order has a total of 10^16 or more, which does not fit the new decimal(18,2) column. Correct it, or restore the backup, before the upgrade.', 1;
            """);

        // 2. The foreign key becomes Restrict and the single-column index is covered by the new composite one.
        migrationBuilder.DropForeignKey(
            name: "FK_RoomOrderDetails_HotelRooms_RoomId",
            table: "RoomOrderDetails");

        migrationBuilder.DropIndex(
            name: "IX_RoomOrderDetails_RoomId",
            table: "RoomOrderDetails");

        // 3. Renames, never drop and add.
        migrationBuilder.RenameTable(
            name: "RoomOrderDetails",
            newName: "Bookings");

        migrationBuilder.Sql("EXEC sp_rename N'dbo.PK_RoomOrderDetails', N'PK_Bookings', N'OBJECT';");

        migrationBuilder.RenameColumn(name: "Name", table: "Bookings", newName: "GuestName");
        migrationBuilder.RenameColumn(name: "Email", table: "Bookings", newName: "GuestEmail");
        migrationBuilder.RenameColumn(name: "CheckInDate", table: "Bookings", newName: "CheckIn");
        migrationBuilder.RenameColumn(name: "CheckOutDate", table: "Bookings", newName: "CheckOut");
        migrationBuilder.RenameColumn(name: "IsPaymentSuccessful", table: "Bookings", newName: "LegacyIsPaid");
        migrationBuilder.RenameColumn(name: "TotalCost", table: "Bookings", newName: "Total");

        // 4. The user key, in the order of architecture 3.2: nullable, new column, copy, then the narrow type.
        migrationBuilder.AlterColumn<string>(
            name: "UserId",
            table: "Bookings",
            type: "nvarchar(max)",
            nullable: true,
            oldClrType: typeof(string),
            oldType: "nvarchar(max)");

        migrationBuilder.AddColumn<string>(
            name: "LegacyUserId",
            table: "Bookings",
            type: "nvarchar(max)",
            nullable: true);

        // A value that matches an account (also when it differs only by case, as the database compares) gets that
        // account's own id; any other value moves to LegacyUserId and UserId becomes null.
        migrationBuilder.Sql(
            """
            UPDATE booking
            SET LegacyUserId = CASE WHEN account.Id IS NULL THEN booking.UserId END,
                UserId = account.Id
            FROM dbo.Bookings AS booking
            LEFT JOIN dbo.Users AS account ON account.Id = booking.UserId;
            """);

        migrationBuilder.AlterColumn<string>(
            name: "UserId",
            table: "Bookings",
            type: "nvarchar(450)",
            maxLength: 450,
            nullable: true,
            oldClrType: typeof(string),
            oldType: "nvarchar(max)",
            oldNullable: true);

        // 5. What the type changes below would lose is written into ReviewNote first. The step reports it and then
        //    clears the note on rows it does not flag. NeedsReview itself is the step's decision (DM-4).
        migrationBuilder.AlterColumn<string>(
            name: "StripeSessionId",
            table: "Bookings",
            type: "nvarchar(max)",
            nullable: true,
            oldClrType: typeof(string),
            oldType: "nvarchar(max)");

        migrationBuilder.AddColumn<string>(
            name: "ReviewNote",
            table: "Bookings",
            type: "nvarchar(500)",
            maxLength: 500,
            nullable: true);

        migrationBuilder.Sql(
            """
            UPDATE dbo.Bookings
            SET ReviewNote = LEFT(
                CASE WHEN CheckIn <> CAST(CAST(CheckIn AS date) AS datetime2) OR CheckOut <> CAST(CAST(CheckOut AS date) AS datetime2)
                    THEN N'[time] Check-in ' + CONVERT(nvarchar(30), CheckIn, 126) + N' and check-out '
                         + CONVERT(nvarchar(30), CheckOut, 126) + N' (UTC) were reduced to their dates. ' ELSE N'' END
                + CASE WHEN DATALENGTH(StripeSessionId) > 510
                    THEN N'[session] A payment session id of ' + CAST(DATALENGTH(StripeSessionId) / 2 AS nvarchar(20))
                         + N' characters was removed; it began ' + LEFT(StripeSessionId, 60) + N'. ' ELSE N'' END, 500)
            WHERE CheckIn <> CAST(CAST(CheckIn AS date) AS datetime2)
               OR CheckOut <> CAST(CAST(CheckOut AS date) AS datetime2)
               OR DATALENGTH(StripeSessionId) > 510;

            UPDATE dbo.Bookings SET StripeSessionId = NULL WHERE DATALENGTH(StripeSessionId) > 510;
            """);

        // 6. Types of the renamed columns.
        migrationBuilder.AlterColumn<DateOnly>(
            name: "CheckIn",
            table: "Bookings",
            type: "date",
            nullable: false,
            oldClrType: typeof(DateTime),
            oldType: "datetime2");

        migrationBuilder.AlterColumn<DateOnly>(
            name: "CheckOut",
            table: "Bookings",
            type: "date",
            nullable: false,
            oldClrType: typeof(DateTime),
            oldType: "datetime2");

        migrationBuilder.AlterColumn<decimal>(
            name: "Total",
            table: "Bookings",
            type: "decimal(18,2)",
            precision: 18,
            scale: 2,
            nullable: false,
            oldClrType: typeof(long),
            oldType: "bigint");

        migrationBuilder.AlterColumn<string>(
            name: "GuestEmail",
            table: "Bookings",
            type: "nvarchar(max)",
            nullable: true,
            oldClrType: typeof(string),
            oldType: "nvarchar(max)");

        migrationBuilder.AlterColumn<bool>(
            name: "LegacyIsPaid",
            table: "Bookings",
            type: "bit",
            nullable: true,
            oldClrType: typeof(bool),
            oldType: "bit");

        migrationBuilder.AlterColumn<string>(
            name: "StripeSessionId",
            table: "Bookings",
            type: "nvarchar(255)",
            maxLength: 255,
            nullable: true,
            oldClrType: typeof(string),
            oldType: "nvarchar(max)",
            oldNullable: true);

        // 7. New columns. Those that need a legacy value are added as null, filled, and then made required, so that
        //    no stray default constraint stays on the table.
        migrationBuilder.AddColumn<int>(name: "Guests", table: "Bookings", type: "int", nullable: true);
        migrationBuilder.AddColumn<decimal>(name: "NightlyRate", table: "Bookings", type: "decimal(18,2)", precision: 18, scale: 2, nullable: true);
        migrationBuilder.AddColumn<decimal>(name: "TaxPercent", table: "Bookings", type: "decimal(5,2)", precision: 5, scale: 2, nullable: true);
        migrationBuilder.AddColumn<decimal>(name: "Subtotal", table: "Bookings", type: "decimal(18,2)", precision: 18, scale: 2, nullable: true);
        migrationBuilder.AddColumn<decimal>(name: "Tax", table: "Bookings", type: "decimal(18,2)", precision: 18, scale: 2, nullable: true);
        migrationBuilder.AddColumn<int>(name: "CancellationWindowDays", table: "Bookings", type: "int", nullable: true);
        migrationBuilder.AddColumn<byte>(name: "Status", table: "Bookings", type: "tinyint", nullable: true);
        migrationBuilder.AddColumn<DateTime>(name: "HoldExpiresUtc", table: "Bookings", type: "datetime2", nullable: true);
        migrationBuilder.AddColumn<string>(name: "CheckoutUrl", table: "Bookings", type: "nvarchar(max)", nullable: true);
        migrationBuilder.AddColumn<string>(name: "PaymentIntentId", table: "Bookings", type: "nvarchar(255)", maxLength: 255, nullable: true);
        migrationBuilder.AddColumn<DateTime>(name: "PaymentReceivedUtc", table: "Bookings", type: "datetime2", nullable: true);
        migrationBuilder.AddColumn<DateTime>(name: "PaymentSettledUtc", table: "Bookings", type: "datetime2", nullable: true);
        migrationBuilder.AddColumn<byte>(name: "RefundState", table: "Bookings", type: "tinyint", nullable: true);
        migrationBuilder.AddColumn<string>(name: "RefundFailureReason", table: "Bookings", type: "nvarchar(500)", maxLength: 500, nullable: true);
        migrationBuilder.AddColumn<string>(name: "RefundId", table: "Bookings", type: "nvarchar(255)", maxLength: 255, nullable: true);
        migrationBuilder.AddColumn<int>(name: "RefundAttempt", table: "Bookings", type: "int", nullable: false, defaultValue: 0);
        migrationBuilder.AddColumn<int>(name: "RefundTries", table: "Bookings", type: "int", nullable: false, defaultValue: 0);
        migrationBuilder.AddColumn<DateTime>(name: "RefundNextTryUtc", table: "Bookings", type: "datetime2", nullable: true);
        migrationBuilder.AddColumn<bool>(name: "NeedsReview", table: "Bookings", type: "bit", nullable: true);
        migrationBuilder.AddColumn<DateTime>(name: "CreatedUtc", table: "Bookings", type: "datetime2", nullable: true);
        migrationBuilder.AddColumn<byte[]>(name: "RowVersion", table: "Bookings", type: "rowversion", rowVersion: true, nullable: false, defaultValue: new byte[0]);

        // 8. Settle the existing rows before the checks exist: Total = Subtotal, no tax, the old fixed window of two
        //    days, status 0 (Unmapped), and a settled payment so that no worker polls an old session.
        migrationBuilder.Sql(
            """
            UPDATE dbo.Bookings
            SET TaxPercent = 0, Subtotal = Total, Tax = 0, CancellationWindowDays = 2, Status = 0, RefundState = 0,
                NeedsReview = 0, PaymentSettledUtc = SYSUTCDATETIME();
            """);

        migrationBuilder.AlterColumn<decimal>(name: "TaxPercent", table: "Bookings", type: "decimal(5,2)", precision: 5, scale: 2, nullable: false, oldClrType: typeof(decimal), oldType: "decimal(5,2)", oldPrecision: 5, oldScale: 2, oldNullable: true);
        migrationBuilder.AlterColumn<decimal>(name: "Subtotal", table: "Bookings", type: "decimal(18,2)", precision: 18, scale: 2, nullable: false, oldClrType: typeof(decimal), oldType: "decimal(18,2)", oldPrecision: 18, oldScale: 2, oldNullable: true);
        migrationBuilder.AlterColumn<decimal>(name: "Tax", table: "Bookings", type: "decimal(18,2)", precision: 18, scale: 2, nullable: false, oldClrType: typeof(decimal), oldType: "decimal(18,2)", oldPrecision: 18, oldScale: 2, oldNullable: true);
        migrationBuilder.AlterColumn<int>(name: "CancellationWindowDays", table: "Bookings", type: "int", nullable: false, oldClrType: typeof(int), oldType: "int", oldNullable: true);
        migrationBuilder.AlterColumn<byte>(name: "Status", table: "Bookings", type: "tinyint", nullable: false, oldClrType: typeof(byte), oldType: "tinyint", oldNullable: true);
        migrationBuilder.AlterColumn<byte>(name: "RefundState", table: "Bookings", type: "tinyint", nullable: false, oldClrType: typeof(byte), oldType: "tinyint", oldNullable: true);
        migrationBuilder.AlterColumn<bool>(name: "NeedsReview", table: "Bookings", type: "bit", nullable: false, oldClrType: typeof(bool), oldType: "bit", oldNullable: true);

        // 9. Checks, foreign keys and indexes.
        migrationBuilder.AddCheckConstraint("CK_Bookings_Amounts", "Bookings", "([Subtotal] >= 0 AND [Tax] >= 0 AND ([NightlyRate] IS NULL OR [NightlyRate] >= 0)) OR [LegacyIsPaid] IS NOT NULL");
        migrationBuilder.AddCheckConstraint("CK_Bookings_Dates", "Bookings", "[CheckOut] > [CheckIn] OR [LegacyIsPaid] IS NOT NULL");
        migrationBuilder.AddCheckConstraint("CK_Bookings_Guests", "Bookings", "[Guests] IS NULL OR [Guests] > 0");
        migrationBuilder.AddCheckConstraint("CK_Bookings_RefundState", "Bookings", "[RefundState] BETWEEN 0 AND 3");
        migrationBuilder.AddCheckConstraint("CK_Bookings_Status", "Bookings", "[Status] BETWEEN 0 AND 6");
        migrationBuilder.AddCheckConstraint("CK_Bookings_TaxPercent", "Bookings", "[TaxPercent] BETWEEN 0 AND 100");
        migrationBuilder.AddCheckConstraint("CK_Bookings_Total", "Bookings", "[Total] = [Subtotal] + [Tax]");

        migrationBuilder.AddForeignKey(
            name: "FK_Bookings_HotelRooms_RoomId",
            table: "Bookings",
            column: "RoomId",
            principalTable: "HotelRooms",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.AddForeignKey(
            name: "FK_Bookings_Users_UserId",
            table: "Bookings",
            column: "UserId",
            principalTable: "Users",
            principalColumn: "Id",
            onDelete: ReferentialAction.Restrict);

        migrationBuilder.DropColumn(
            name: "IsBooked",
            table: "HotelRooms");

        migrationBuilder.CreateTable(
            name: "BookingStatusChanges",
            columns: table => new
            {
                Id = table.Column<long>(type: "bigint", nullable: false)
                    .Annotation("SqlServer:Identity", "1, 1"),
                BookingId = table.Column<int>(type: "int", nullable: false),
                Status = table.Column<byte>(type: "tinyint", nullable: true),
                RefundState = table.Column<byte>(type: "tinyint", nullable: true),
                AtUtc = table.Column<DateTime>(type: "datetime2", nullable: false),
                ActorUserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                ActorName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_BookingStatusChanges", x => x.Id);
                table.ForeignKey(
                    name: "FK_BookingStatusChanges_Bookings_BookingId",
                    column: x => x.BookingId,
                    principalTable: "Bookings",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_Bookings_HoldExpiresUtc",
            table: "Bookings",
            column: "HoldExpiresUtc",
            filter: "[PaymentSettledUtc] IS NULL");

        migrationBuilder.CreateIndex(
            name: "IX_Bookings_PaymentIntentId",
            table: "Bookings",
            column: "PaymentIntentId",
            unique: true,
            filter: "[PaymentIntentId] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_Bookings_RefundId",
            table: "Bookings",
            column: "RefundId",
            unique: true,
            filter: "[RefundId] IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_Bookings_RefundState_RefundNextTryUtc",
            table: "Bookings",
            columns: new[] { "RefundState", "RefundNextTryUtc" },
            filter: "[RefundState] = 1");

        migrationBuilder.CreateIndex(
            name: "IX_Bookings_RoomId_CheckIn_CheckOut",
            table: "Bookings",
            columns: new[] { "RoomId", "CheckIn", "CheckOut" })
            .Annotation("SqlServer:Include", new[] { "Status", "HoldExpiresUtc" });

        migrationBuilder.CreateIndex(
            name: "IX_Bookings_Status_HoldExpiresUtc",
            table: "Bookings",
            columns: new[] { "Status", "HoldExpiresUtc" });

        migrationBuilder.CreateIndex(
            name: "IX_Bookings_StripeSessionId",
            table: "Bookings",
            column: "StripeSessionId");

        migrationBuilder.CreateIndex(
            name: "IX_Bookings_UserId_Id",
            table: "Bookings",
            columns: new[] { "UserId", "Id" },
            descending: new[] { false, true });

        migrationBuilder.CreateIndex(
            name: "IX_BookingStatusChanges_BookingId_Id",
            table: "BookingStatusChanges",
            columns: new[] { "BookingId", "Id" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Not a rollback plan (architecture 3.2): the upgrade settles and converts values that cannot be restored.
        throw new NotSupportedException("The Bookings migration cannot be undone. Restore the backup taken before the upgrade.");
    }
}
