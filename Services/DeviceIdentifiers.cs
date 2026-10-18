using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace AssetHub.Api.Services;

/// <summary>
/// Device types with their own Add/Edit form, and the identifiers they use instead of a serial:
/// a Mobile has a unique IMEI, a SIM Line a unique phone number. Both are stored normalized and
/// protected by filtered unique indexes (NULL allowed).
/// </summary>
public static partial class DeviceIdentifiers
{
    public const string SimLineType = "SIM Line";
    public const string MobileType = "Mobile";

    public const string ImeiIndexName = "IX_Devices_ImeiSerial";
    public const string PhoneNumberIndexName = "IX_Devices_PhoneNumber";

    public const int ImeiMaxLength = 100;
    public const int AccessorySerialMaxLength = 100;

    public static readonly string[] SimCarriers = { "Vodafone", "Orange", "Etisalat", "WE" };

    public const string TabletType = "Tablet";
    public const string UsbFlashType = "USB Flash";
    /// <summary>A 4G internet flash with a SIM inside: it has an IMEI and the SIM Line fields.</summary>
    public const string UsbModemType = "USB Modem";

    public static bool IsSimLine(string? type) => IsType(type, SimLineType);
    public static bool IsMobile(string? type) => IsType(type, MobileType);
    public static bool IsTablet(string? type) => IsType(type, TabletType);
    public static bool IsUsbFlash(string? type) => IsType(type, UsbFlashType);
    public static bool IsUsbModem(string? type) => IsType(type, UsbModemType);

    /// <summary>Types that hold a SIM: they keep a carrier, phone number and plan; every other type has none.</summary>
    public static bool HasSim(string? type) => IsSimLine(type) || IsUsbModem(type);

    private static bool IsType(string? type, string name) => string.Equals(type?.Trim(), name, StringComparison.OrdinalIgnoreCase);

    /// <summary>The carrier as listed in <see cref="SimCarriers"/> (any casing accepted), or null if not one of them.</summary>
    public static string? CanonicalCarrier(string? carrier) =>
        SimCarriers.FirstOrDefault(x => string.Equals(x, carrier?.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>Removes all whitespace; empty becomes null (no IMEI).</summary>
    public static string? NormalizeImei(string? imei)
    {
        var compact = WhitespaceRegex().Replace(imei ?? "", "");
        return compact.Length == 0 ? null : compact;
    }

    /// <summary>Removes whitespace and dashes; empty becomes null (no number).</summary>
    public static string? NormalizePhoneNumber(string? phoneNumber)
    {
        var compact = WhitespaceOrDashRegex().Replace(phoneNumber ?? "", "");
        return compact.Length == 0 ? null : compact;
    }

    /// <summary>Exactly 15 digits.</summary>
    public static bool IsValidImei(string imei) => ImeiRegex().IsMatch(imei);

    /// <summary>Egyptian mobile number: 11 digits starting with 010, 011, 012 or 015.</summary>
    public static bool IsValidEgyptianMobile(string phoneNumber) => EgyptianMobileRegex().IsMatch(phoneNumber);

    public static string ImeiConflictMessage(string imei, string deviceCode) =>
        $"IMEI {imei} already exists on {deviceCode}";

    public static string PhoneNumberConflictMessage(string phoneNumber, string deviceCode) =>
        $"Phone number {phoneNumber} already exists on {deviceCode}";

    /// <summary>True when the save failed on the named unique index (e.g. two requests raced).</summary>
    public static bool IsUniqueViolation(DbUpdateException ex, string indexName) =>
        ex.InnerException is SqlException { Number: 2601 or 2627 } sql &&
        sql.Message.Contains(indexName, StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();

    [GeneratedRegex(@"[\s-]+")]
    private static partial Regex WhitespaceOrDashRegex();

    [GeneratedRegex(@"^[0-9]{15}$")]
    private static partial Regex ImeiRegex();

    [GeneratedRegex(@"^01[0125][0-9]{8}$")]
    private static partial Regex EgyptianMobileRegex();
}
