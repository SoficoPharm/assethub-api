using Microsoft.AspNetCore.Http;

namespace AssetHub.Api.DTOs;

/// <summary>Multipart form. Optional fields are nullable; see CreateUserRequest.</summary>
public class CreateDeviceRequest
{
    public string? DeviceName { get; set; }

    public string? ImeiSerial { get; set; }
    public string? SerialNumber { get; set; }

    public string? DeviceType { get; set; }
    public string? Platform { get; set; }

    public string? Brand { get; set; }
    public string? Model { get; set; }
    public string? Ram { get; set; }

    public string? Storage { get; set; }
    public string? Storage1 { get; set; }
    public string? Storage2 { get; set; }

    public string? Cpu { get; set; }
    public string? Gpu { get; set; }
    public int? Screens { get; set; }
    /// <summary>Text, parsed with a "." decimal separator regardless of server culture (e.g. "15.6").</summary>
    public string? ScreenSizeInches { get; set; }
    public bool Printer { get; set; }
    public bool Scanner { get; set; }
    public bool Headphone { get; set; }
    /// <summary>Accessory serials are kept only while the accessory is checked.</summary>
    public string? PrinterSerial { get; set; }
    public string? ScannerSerial { get; set; }
    public string? HeadphoneSerial { get; set; }

    /// <summary>SIM Line only.</summary>
    public string? SimCarrier { get; set; }
    /// <summary>SIM Line only. Spaces and dashes are removed before validation.</summary>
    public string? PhoneNumber { get; set; }
    /// <summary>SIM Line only; ignored for other types.</summary>
    public int? SimPlanId { get; set; }

    /// <summary>Optional. Must be an active branch, except that a device keeps the branch it already has.</summary>
    public int? BranchId { get; set; }

    /// <summary>Laptop/Desktop only (cleared for other types). Filled by the JSON import; only OsName is typed.</summary>
    public string? OsName { get; set; }
    public string? OsVersion { get; set; }
    public string? OsBuild { get; set; }
    public string? TpmVersion { get; set; }
    public bool? SecureBoot { get; set; }
    public bool? Win11Ready { get; set; }
    /// <summary>ISO 8601 text (the scan's scanDate); stored in UTC. A value without an offset is taken as UTC.</summary>
    public string? LastScanAt { get; set; }

    public string? Status { get; set; }
    public string? Notes { get; set; }
    public string? InternalNotes { get; set; }

    public string? ImageUrl { get; set; }
    public IFormFile? ImageFile { get; set; }
}