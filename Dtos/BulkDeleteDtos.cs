namespace AssetHub.Api.DTOs;

/// <summary>Body of POST /api/Devices/bulk-delete.</summary>
public class BulkDeleteDevicesRequest
{
    public List<string>? Codes { get; set; }
}

public static class BulkDeleteOutcomes
{
    public const string Deleted = "deleted";
    public const string Skipped = "skipped";
}

public class BulkDeleteResultDto
{
    public string Code { get; set; } = string.Empty;
    /// <summary>Null when the device was not found.</summary>
    public string? Name { get; set; }
    /// <summary>One of BulkDeleteOutcomes.</summary>
    public string Outcome { get; set; } = string.Empty;
    /// <summary>Why it was skipped; null when deleted.</summary>
    public string? Reason { get; set; }
}

public class BulkDeleteResponseDto
{
    public int Deleted { get; set; }
    public int Skipped { get; set; }
    /// <summary>One entry per distinct requested code, in request order.</summary>
    public List<BulkDeleteResultDto> Results { get; set; } = new();
}
