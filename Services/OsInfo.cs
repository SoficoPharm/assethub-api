namespace AssetHub.Api.Services;

/// <summary>Windows family of a device's OsName, used by the devices list filter and the reports.</summary>
public static class OsInfo
{
    public const string Windows10 = "Windows 10";
    public const string Windows11 = "Windows 11";
    public const string Unknown = "Unknown";

    public const int OsNameMaxLength = 200;
    public const int OsFieldMaxLength = 50;

    /// <summary>"Windows 11", "Windows 10" or "Unknown" (empty or any other OS).</summary>
    public static string Family(string? osName)
    {
        if (string.IsNullOrWhiteSpace(osName))
            return Unknown;

        if (osName.Contains(Windows11, StringComparison.OrdinalIgnoreCase))
            return Windows11;

        if (osName.Contains(Windows10, StringComparison.OrdinalIgnoreCase))
            return Windows10;

        return Unknown;
    }
}
