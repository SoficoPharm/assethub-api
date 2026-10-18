using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AssetHub.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddSimLineMobileAndHeadphone : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // 1. Normalize existing IMEIs the same way the API does (DeviceIdentifiers.NormalizeImei):
            //    remove all whitespace, empty -> NULL.
            migrationBuilder.Sql(@"
UPDATE Devices
SET ImeiSerial = NULLIF(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(ImeiSerial,
        N' ', N''), CHAR(9), N''), CHAR(10), N''), CHAR(13), N''), NCHAR(160), N''), N'')
WHERE ImeiSerial IS NOT NULL;");

            // 2. Stop with a readable error if duplicates remain or an IMEI is too long for the new
            //    column; nothing is deleted here. The migration runs in a transaction, so the
            //    UPDATE above is rolled back too.
            migrationBuilder.Sql(@"
DECLARE @dups nvarchar(max) = (
    SELECT STRING_AGG(CONCAT(ImeiSerial, ' (', Devices, ' devices)'), ', ')
    FROM (SELECT ImeiSerial, COUNT(*) AS Devices
          FROM Devices
          WHERE ImeiSerial IS NOT NULL
          GROUP BY ImeiSerial
          HAVING COUNT(*) > 1) AS d);

IF @dups IS NOT NULL
BEGIN
    DECLARE @msg nvarchar(2048) = CONCAT('Duplicate device IMEIs must be resolved first: ', @dups);
    THROW 50051, @msg, 1;
END

DECLARE @long nvarchar(max) = (
    SELECT STRING_AGG(DeviceCode, ', ') FROM Devices WHERE LEN(ImeiSerial) > 100);

IF @long IS NOT NULL
BEGIN
    DECLARE @longMsg nvarchar(2048) = CONCAT('IMEIs longer than 100 characters must be shortened first: ', @long);
    THROW 50052, @longMsg, 1;
END");

            // 3. Columns, then filtered unique indexes: NULL IMEIs / phone numbers are still allowed.
            migrationBuilder.AlterColumn<string>(
                name: "ImeiSerial",
                table: "Devices",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(max)",
                oldNullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "Headphone",
                table: "Devices",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "HeadphoneSerial",
                table: "Devices",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PhoneNumber",
                table: "Devices",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PrinterSerial",
                table: "Devices",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ScannerSerial",
                table: "Devices",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SimCarrier",
                table: "Devices",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Devices_ImeiSerial",
                table: "Devices",
                column: "ImeiSerial",
                unique: true,
                filter: "[ImeiSerial] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Devices_PhoneNumber",
                table: "Devices",
                column: "PhoneNumber",
                unique: true,
                filter: "[PhoneNumber] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // The IMEI normalization is not reverted (original spacing is not kept).
            migrationBuilder.DropIndex(
                name: "IX_Devices_ImeiSerial",
                table: "Devices");

            migrationBuilder.DropIndex(
                name: "IX_Devices_PhoneNumber",
                table: "Devices");

            migrationBuilder.DropColumn(
                name: "Headphone",
                table: "Devices");

            migrationBuilder.DropColumn(
                name: "HeadphoneSerial",
                table: "Devices");

            migrationBuilder.DropColumn(
                name: "PhoneNumber",
                table: "Devices");

            migrationBuilder.DropColumn(
                name: "PrinterSerial",
                table: "Devices");

            migrationBuilder.DropColumn(
                name: "ScannerSerial",
                table: "Devices");

            migrationBuilder.DropColumn(
                name: "SimCarrier",
                table: "Devices");

            migrationBuilder.AlterColumn<string>(
                name: "ImeiSerial",
                table: "Devices",
                type: "nvarchar(max)",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(100)",
                oldMaxLength: 100,
                oldNullable: true);
        }
    }
}
