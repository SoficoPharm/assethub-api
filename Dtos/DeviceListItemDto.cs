namespace AssetHub.Api.DTOs;

/// <summary>One device as returned by GET /api/Devices, /available and /by-code/{code}.</summary>
public class DeviceListItemDto
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Code { get; set; } = string.Empty;
    /// <summary>SerialNumber, else IMEI, else phone number.</summary>
    public string? Serial { get; set; }
    public string? ImeiSerial { get; set; }
    public string? SerialNumber { get; set; }
    public string Type { get; set; } = string.Empty;
    public string Platform { get; set; } = string.Empty;
    public string Brand { get; set; } = string.Empty;
    public string Model { get; set; } = string.Empty;
    public string Ram { get; set; } = string.Empty;
    public string Storage { get; set; } = string.Empty;
    public string? Storage1 { get; set; }
    public string? Storage2 { get; set; }
    public string? Cpu { get; set; }
    public string? Gpu { get; set; }
    public int? Screens { get; set; }

    public decimal? ScreenSizeInches { get; set; }
    public bool Printer { get; set; }
    public bool Scanner { get; set; }
    public bool Headphone { get; set; }
    public string? PrinterSerial { get; set; }
    public string? ScannerSerial { get; set; }
    public string? HeadphoneSerial { get; set; }
    public string? SimCarrier { get; set; }
    public string? PhoneNumber { get; set; }
    public int? SimPlanId { get; set; }
    public string? SimPlanName { get; set; }

    public int? BranchId { get; set; }
    public string? BranchName { get; set; }
    public string? BranchCode { get; set; }

    public string? OsName { get; set; }
    public string? OsVersion { get; set; }
    public string? OsBuild { get; set; }
    public string? TpmVersion { get; set; }
    public bool? SecureBoot { get; set; }
    public bool? Win11Ready { get; set; }
    public DateTime? LastScanAt { get; set; }

    public string Status { get; set; } = string.Empty;
    public string Notes { get; set; } = string.Empty;
    public string? InternalNotes { get; set; }
    public string? ImageUrl { get; set; }
    /// <summary>Full name of the assigned employee, or "—".</summary>
    public string AssignedUser { get; set; } = "—";
    public string Initials { get; set; } = string.Empty;
    /// <summary>EmployeeId of the assigned employee; null when not assigned.</summary>
    public string? EmployeeId { get; set; }

    /// <summary>Only true in the SuperAdmin "Show deleted" list.</summary>
    public bool IsDeleted { get; set; }
    public DateTime? DeletedAt { get; set; }
    public string? DeletedBy { get; set; }
}
