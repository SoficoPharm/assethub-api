namespace AssetHub.Api.Models;

public class Device
{
    public int Id { get; set; }

    public string DeviceCode { get; set; } = string.Empty;
    public string DeviceName { get; set; } = string.Empty;

    public string? ImeiSerial { get; set; }
    public string? SerialNumber { get; set; }

    public string DeviceType { get; set; } = string.Empty;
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
    /// <summary>Screen size in inches (7–100, one decimal), e.g. 15.6. Stored as decimal(4,1).</summary>
    public decimal? ScreenSizeInches { get; set; }
    public bool Printer { get; set; } = false;
    public bool Scanner { get; set; } = false;
    public bool Headphone { get; set; } = false;
    /// <summary>Serial of the accessory; null when the accessory is not checked.</summary>
    public string? PrinterSerial { get; set; }
    public string? ScannerSerial { get; set; }
    public string? HeadphoneSerial { get; set; }

    /// <summary>SIM Line only: one of DeviceIdentifiers.SimCarriers.</summary>
    public string? SimCarrier { get; set; }
    /// <summary>SIM Line only: Egyptian mobile number, digits only (e.g. 01012345678). Unique.</summary>
    public string? PhoneNumber { get; set; }
    /// <summary>SIM Line only: a plan of the same carrier. Null for every other type.</summary>
    public int? SimPlanId { get; set; }
    public SimPlan? SimPlan { get; set; }

    public string Status { get; set; } = DeviceStatuses.Available;
    public string Notes { get; set; } = string.Empty;
    public string? InternalNotes { get; set; }
    public string? ImageUrl { get; set; }

    public int? AssignedUserId { get; set; }
    public AppUser? AssignedUser { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}