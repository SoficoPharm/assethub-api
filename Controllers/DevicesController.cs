using System.Globalization;
using System.Linq.Expressions;
using AssetHub.Api.Data;
using AssetHub.Api.Authorization;
using AssetHub.Api.DTOs;
using AssetHub.Api.Infrastructure;
using AssetHub.Api.Services;
using AssetHub.Api.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AssetHub.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class DevicesController : ControllerBase
{
    private readonly AppDbContext _context;
    private readonly AuditService _audit;
    private readonly IWebHostEnvironment _environment;
    private readonly ICurrentUser _currentUser;

    public DevicesController(AppDbContext context, IWebHostEnvironment environment, AuditService audit, ICurrentUser currentUser)
    {
        _context = context;
        _audit = audit;
        _environment = environment;
        _currentUser = currentUser;
    }

    /// <summary>
    /// The shape shared by GET /api/Devices, /available and /by-code. GetInitials runs on the
    /// client, which EF allows in the final projection.
    /// </summary>
    private static readonly Expression<Func<Device, DeviceListItemDto>> ToListItem = device => new DeviceListItemDto
    {
        Id = device.Id,
        Name = device.DeviceName,
        Code = device.DeviceCode,
        Serial = !string.IsNullOrWhiteSpace(device.SerialNumber) ? device.SerialNumber : device.ImeiSerial ?? device.PhoneNumber,
        ImeiSerial = device.ImeiSerial,
        SerialNumber = device.SerialNumber,
        Type = device.DeviceType,
        Platform = device.Platform,
        Brand = device.Brand,
        Model = device.Model,
        Ram = device.Ram,
        Storage = device.Storage,
        Storage1 = device.Storage1,
        Storage2 = device.Storage2,
        Cpu = device.Cpu,
        Gpu = device.Gpu,
        Screens = device.Screens,

        ScreenSizeInches = device.ScreenSizeInches,
        Printer = device.Printer,
        Scanner = device.Scanner,
        Headphone = device.Headphone,
        PrinterSerial = device.PrinterSerial,
        ScannerSerial = device.ScannerSerial,
        HeadphoneSerial = device.HeadphoneSerial,
        SimCarrier = device.SimCarrier,
        PhoneNumber = device.PhoneNumber,
        SimPlanId = device.SimPlanId,
        SimPlanName = device.SimPlan == null ? null : device.SimPlan.Name,
        BranchId = device.BranchId,
        BranchName = device.Branch == null ? null : device.Branch.Name,
        BranchCode = device.Branch == null ? null : device.Branch.Code,
        OsName = device.OsName,
        OsVersion = device.OsVersion,
        OsBuild = device.OsBuild,
        TpmVersion = device.TpmVersion,
        SecureBoot = device.SecureBoot,
        Win11Ready = device.Win11Ready,
        LastScanAt = device.LastScanAt,
        Status = device.Status,
        Notes = device.Notes,
        InternalNotes = device.InternalNotes,
        ImageUrl = device.ImageUrl,
        AssignedUser = device.AssignedUser == null ? "—" : device.AssignedUser.FullName,
        Initials = device.AssignedUser == null ? "" : GetInitials(device.AssignedUser.FullName),
        EmployeeId = device.AssignedUser == null ? null : device.AssignedUser.EmployeeId,
        IsDeleted = device.IsDeleted,
        DeletedAt = device.DeletedAt,
        DeletedBy = device.DeletedBy
    };

    /// <summary>
    /// Deleted devices are hidden. A SuperAdmin can list them too with ?includeDeleted=true
    /// (the "Show deleted" toggle); anyone else gets 403 for that.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> GetDevices([FromQuery] bool includeDeleted = false)
    {
        var query = _context.Devices.AsNoTracking();

        if (includeDeleted)
        {
            if (!User.IsInRole(Roles.SuperAdmin))
                return Forbid();

            query = query.IgnoreQueryFilters();
        }

        var devices = await query
            .OrderByDescending(x => x.Id)
            .Select(ToListItem)
            .ToListAsync();

        return Ok(devices);
    }

    [HttpGet("available")]
    public async Task<IActionResult> GetAvailableDevices()
    {
        var devices = await _context.Devices
            .AsNoTracking()
            .Where(x => x.Status == DeviceStatuses.Available)
            .OrderBy(x => x.DeviceName)
            .Select(ToListItem)
            .ToListAsync();

        return Ok(devices);
    }

    [HttpGet("by-code/{code}")]
    public async Task<IActionResult> GetDeviceByCode(string code)
    {
        var device = await _context.Devices
            .AsNoTracking()
            .Where(x => x.DeviceCode == code)
            .Select(ToListItem)
            .FirstOrDefaultAsync();

        if (device == null)
            return NotFound(new { message = "Device not found" });

        return Ok(device);
    }

    /// <summary>Lets the add/edit forms warn about a duplicate serial before saving.</summary>
    [Authorize(Policy = Policies.CanCreateOrEdit)]
    [HttpGet("check-serial")]
    public async Task<IActionResult> CheckSerial([FromQuery] string? serial, [FromQuery] string? excludeCode)
    {
        var normalized = SerialNumbers.Normalize(serial);

        int? excludeId = null;
        if (!string.IsNullOrWhiteSpace(excludeCode))
        {
            excludeId = await _context.Devices
                .Where(x => x.DeviceCode == excludeCode)
                .Select(x => (int?)x.Id)
                .FirstOrDefaultAsync();
        }

        var owner = await FindSerialOwnerAsync(normalized, excludeId);

        return Ok(new
        {
            exists = owner != null,
            deviceCode = owner?.DeviceCode,
            deviceName = owner?.DeviceName,
            // A deleted device keeps its serial; the form says it can be restored.
            isDeleted = owner?.IsDeleted ?? false
        });
    }

    [Authorize(Policy = Policies.CanCreateOrEdit)]
    [HttpPost]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(25_000_000)]
    public async Task<IActionResult> CreateDevice([FromForm] CreateDeviceRequest request)
    {
        var fieldError = ValidateDevice(request, out var values)
                         ?? await ValidateSimPlanAsync(request, values, currentPlanId: null)
                         ?? await BranchRules.ValidateAsync(_context, request.BranchId, currentBranchId: null);
        if (fieldError != null)
            return BadRequest(new { message = fieldError });

        var status = string.IsNullOrWhiteSpace(request.Status) ? DeviceStatuses.Available : request.Status.Trim();

        if (!DeviceStatuses.Editable.Contains(status))
            return BadRequest(new { message = $"Status must be one of: {string.Join(", ", DeviceStatuses.Editable)}. Use Assignments to assign a device." });

        var conflict = await FindUniqueConflictAsync(values, excludeDeviceId: null);
        if (conflict != null)
            return conflict;

        var imageUrl = await SaveDeviceImageAsync(request.ImageFile);

        if (string.IsNullOrWhiteSpace(imageUrl))
            imageUrl = request.ImageUrl?.Trim();

        var device = new Device
        {
            // Deleted devices keep their codes, so they count when picking the next one.
            DeviceCode = await CodeGenerator.NextAsync(_context.Devices.IgnoreQueryFilters().Select(x => x.DeviceCode), "DEV-", 4),
            Status = status,
            ImageUrl = imageUrl,
            CreatedAt = DateTime.UtcNow
        };
        ApplyFields(device, request, values);

        _context.Devices.Add(device);

        _audit.Log(AuditActions.Create, $"{device.DeviceName} ({device.DeviceCode})", $"Added device {device.DeviceName}");

        var raceConflict = await SaveCheckingUniqueAsync(values, excludeDeviceId: null);
        if (raceConflict != null)
            return raceConflict;

        return Ok(new
        {
            message = "Device created successfully",
            device.DeviceCode,
            device.ImageUrl
        });
    }

    [Authorize(Policy = Policies.CanCreateOrEdit)]
    [HttpPut("by-code/{code}")]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(25_000_000)]
    public async Task<IActionResult> UpdateDeviceByCode(string code, [FromForm] CreateDeviceRequest request)
    {
        var device = await _context.Devices
            .Include(x => x.AssignedUser)
            .FirstOrDefaultAsync(x => x.DeviceCode == code);

        if (device == null)
            return NotFound(new { message = "Device not found" });

        var fieldError = ValidateDevice(request, out var values)
                         ?? await ValidateSimPlanAsync(request, values, currentPlanId: device.SimPlanId)
                         ?? await BranchRules.ValidateAsync(_context, request.BranchId, currentBranchId: device.BranchId);
        if (fieldError != null)
            return BadRequest(new { message = fieldError });

        var conflict = await FindUniqueConflictAsync(values, excludeDeviceId: device.Id);
        if (conflict != null)
            return conflict;

        var status = string.IsNullOrWhiteSpace(request.Status) ? device.Status : request.Status.Trim();
        var statusError = await ApplyStatusChangeAsync(device, status);
        if (statusError != null)
            return BadRequest(new { message = statusError });

        var imageUrl = await SaveDeviceImageAsync(request.ImageFile);

        ApplyFields(device, request, values);

        if (!string.IsNullOrWhiteSpace(imageUrl))
            device.ImageUrl = imageUrl;
        else if (!string.IsNullOrWhiteSpace(request.ImageUrl))
            device.ImageUrl = request.ImageUrl.Trim();

        _audit.Log(AuditActions.Update, $"{device.DeviceName} ({device.DeviceCode})", $"Updated device {device.DeviceName}");

        var raceConflict = await SaveCheckingUniqueAsync(values, excludeDeviceId: device.Id);
        if (raceConflict != null)
            return raceConflict;

        return Ok(new
        {
            message = "Device updated successfully",
            device.ImageUrl
        });
    }

    [Authorize(Policy = Policies.CanCreateOrEdit)]
    [HttpPut("{id:int}/status")]
    public async Task<IActionResult> UpdateStatus(int id, [FromBody] string status)
    {
        var device = await _context.Devices
            .Include(x => x.AssignedUser)
            .FirstOrDefaultAsync(x => x.Id == id);

        if (device == null)
            return NotFound(new { message = "Device not found" });

        var statusError = await ApplyStatusChangeAsync(device, status?.Trim() ?? "");
        if (statusError != null)
            return BadRequest(new { message = statusError });

        _audit.Log(
            device.Status == DeviceStatuses.Lost ? AuditActions.Alert : AuditActions.Update,
            $"{device.DeviceName} ({device.DeviceCode})",
            $"Changed device status to {device.Status}");

        await _context.SaveChangesAsync();

        return Ok(new { message = "Device status updated successfully" });
    }

    /// <summary>
    /// Soft delete: the device is hidden everywhere but keeps its history, and its serial, IMEI,
    /// phone number and code stay taken. Refused (409) while the device is assigned.
    /// </summary>
    [Authorize(Policy = Policies.CanDelete)]
    [HttpDelete("by-code/{code}")]
    public async Task<IActionResult> DeleteDeviceByCode(string code)
    {
        var device = await _context.Devices
            .Include(x => x.AssignedUser)
            .FirstOrDefaultAsync(x => x.DeviceCode == code);

        if (device == null)
            return NotFound(new { message = "Device not found" });

        var refusal = await DeleteRefusalAsync(device);
        if (refusal != null)
            return Conflict(new { message = $"This device is {refusal}" });

        SoftDelete(device);
        await _context.SaveChangesAsync();

        return Ok(new { message = "Device deleted successfully" });
    }

    public const int BulkDeleteMaxDevices = 500;

    /// <summary>
    /// Soft-deletes each device on its own (one save and one audit entry per device), so one
    /// refused device does not stop the others. Returns what happened to every code.
    /// </summary>
    [Authorize(Policy = Policies.CanDelete)]
    [HttpPost("bulk-delete")]
    public async Task<IActionResult> BulkDelete([FromBody] BulkDeleteDevicesRequest request)
    {
        var codes = (request.Codes ?? new List<string>())
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (codes.Count == 0)
            return BadRequest(new { message = "Select at least one device" });

        if (codes.Count > BulkDeleteMaxDevices)
            return BadRequest(new { message = $"At most {BulkDeleteMaxDevices} devices can be deleted at once" });

        var response = new BulkDeleteResponseDto();

        foreach (var code in codes)
        {
            var device = await _context.Devices
                .IgnoreQueryFilters()
                .Include(x => x.AssignedUser)
                .FirstOrDefaultAsync(x => x.DeviceCode == code);

            var result = new BulkDeleteResultDto { Code = device?.DeviceCode ?? code, Name = device?.DeviceName };

            var reason = device == null ? "Device not found"
                : device.IsDeleted ? "Already deleted"
                : await DeleteRefusalAsync(device) is { } refusal ? $"{device.DeviceCode} is {refusal}"
                : null;

            if (reason == null)
            {
                SoftDelete(device!);
                await _context.SaveChangesAsync();
                result.Outcome = BulkDeleteOutcomes.Deleted;
                response.Deleted++;
            }
            else
            {
                result.Outcome = BulkDeleteOutcomes.Skipped;
                result.Reason = reason;
                response.Skipped++;
            }

            response.Results.Add(result);
        }

        return Ok(response);
    }

    /// <summary>SuperAdmin only: brings a deleted device back, exactly as it was.</summary>
    [Authorize(Policy = Policies.RequireSuperAdmin)]
    [HttpPut("by-code/{code}/restore")]
    public async Task<IActionResult> RestoreDevice(string code)
    {
        var device = await _context.Devices
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => x.DeviceCode == code);

        if (device == null)
            return NotFound(new { message = "Device not found" });

        if (!device.IsDeleted)
            return BadRequest(new { message = "This device is not deleted" });

        device.IsDeleted = false;
        device.DeletedAt = null;
        device.DeletedBy = null;

        _audit.Log(AuditActions.Restore, $"{device.DeviceName} ({device.DeviceCode})", $"Restored device {device.DeviceName}");

        await _context.SaveChangesAsync();

        return Ok(new { message = "Device restored successfully" });
    }

    /// <summary>
    /// Why the device can't be deleted, completing "This device is ..." (e.g. "assigned to Ahmed.
    /// Return it from Ahmed first."), or null when it can.
    /// </summary>
    private async Task<string?> DeleteRefusalAsync(Device device)
    {
        var assigned = device.Status == DeviceStatuses.Assigned
                       || device.AssignedUserId != null
                       || await _context.Assignments.AnyAsync(x => x.DeviceId == device.Id && x.Status == AssignmentStatuses.Active);

        if (!assigned)
            return null;

        var employee = device.AssignedUser?.FullName;
        if (employee == null)
        {
            employee = await _context.Assignments
                .Where(x => x.DeviceId == device.Id && x.Status == AssignmentStatuses.Active)
                .Select(x => x.User.FullName)
                .FirstOrDefaultAsync();
        }

        return employee == null
            ? "assigned. Return it first."
            : $"assigned to {employee}. Return it from {employee} first.";
    }

    /// <summary>Marks the device deleted (who and when from the token) and adds the audit entry; the caller saves.</summary>
    private void SoftDelete(Device device)
    {
        device.IsDeleted = true;
        device.DeletedAt = DateTime.UtcNow;
        // DeletedBy is nvarchar(200).
        var deletedBy = _currentUser.DisplayName;
        device.DeletedBy = deletedBy.Length > 200 ? deletedBy[..200] : deletedBy;

        _audit.Log(AuditActions.Delete, $"{device.DeviceName} ({device.DeviceCode})", $"Deleted device {device.DeviceName}");
    }

    /// <summary>Device types (case-insensitive) that must have RAM, Storage and CPU.</summary>
    private static readonly string[] TypesRequiringHardware = { "Laptop", "Desktop" };

    /// <summary>
    /// Device types (case-insensitive) that may be saved without a serial number. A Mobile and a
    /// USB Modem have an IMEI instead; a SIM Line's and a USB Flash's serial are optional.
    /// </summary>
    private static readonly string[] TypesWithoutSerial =
    {
        "Bag", DeviceIdentifiers.SimLineType, DeviceIdentifiers.MobileType, DeviceIdentifiers.UsbFlashType, DeviceIdentifiers.UsbModemType
    };

    public const decimal MinScreenSizeInches = 7m;
    public const decimal MaxScreenSizeInches = 100m;

    /// <summary>The normalized values of a request that passed <see cref="ValidateDevice"/>.</summary>
    private sealed class DeviceValues
    {
        public string DeviceName { get; set; } = "";
        public string DeviceType { get; set; } = "";
        public bool IsSimLine { get; set; }
        /// <summary>SIM Line or USB Modem: keeps carrier, phone number and plan; has no hardware or accessories.</summary>
        public bool HasSim { get; set; }
        public string? Serial { get; set; }
        public string? Imei { get; set; }
        public string? SimCarrier { get; set; }
        public string? PhoneNumber { get; set; }
        public int? SimPlanId { get; set; }
        public decimal? ScreenSizeInches { get; set; }
        public string? PrinterSerial { get; set; }
        public string? ScannerSerial { get; set; }
        public string? HeadphoneSerial { get; set; }
        /// <summary>Laptop/Desktop only; null for every other type.</summary>
        public string? OsName { get; set; }
        public string? OsVersion { get; set; }
        public string? OsBuild { get; set; }
        public string? TpmVersion { get; set; }
        public bool? SecureBoot { get; set; }
        public bool? Win11Ready { get; set; }
        public DateTime? LastScanAt { get; set; }
    }

    /// <summary>
    /// The operating system fields of a Laptop/Desktop (from the scan file). Text is trimmed, and
    /// empty or "Unknown" is stored as null. Returns an error message, or null when valid.
    /// </summary>
    private static string? ReadOsInfo(CreateDeviceRequest request, DeviceValues values)
    {
        static string? Clean(string? text)
        {
            var trimmed = text?.Trim();
            return string.IsNullOrEmpty(trimmed) || trimmed.Equals(OsInfo.Unknown, StringComparison.OrdinalIgnoreCase) ? null : trimmed;
        }

        values.OsName = Clean(request.OsName);
        values.OsVersion = Clean(request.OsVersion);
        values.OsBuild = Clean(request.OsBuild);
        values.TpmVersion = Clean(request.TpmVersion);
        values.SecureBoot = request.SecureBoot;
        values.Win11Ready = request.Win11Ready;

        if (values.OsName?.Length > OsInfo.OsNameMaxLength)
            return $"OS name can be at most {OsInfo.OsNameMaxLength} characters";

        foreach (var (field, value) in new[] { ("OS version", values.OsVersion), ("OS build", values.OsBuild), ("TPM version", values.TpmVersion) })
        {
            if (value?.Length > OsInfo.OsFieldMaxLength)
                return $"{field} can be at most {OsInfo.OsFieldMaxLength} characters";
        }

        if (!string.IsNullOrWhiteSpace(request.LastScanAt))
        {
            if (!DateTimeOffset.TryParse(request.LastScanAt.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var scannedAt))
                return "Last scan date must be a date and time, e.g. 2026-10-26T09:30:00Z";

            values.LastScanAt = scannedAt.UtcDateTime;
        }

        return null;
    }

    /// <summary>"N/A" does not count as a value where a field is required.</summary>
    private static bool IsMissing(string? value) =>
        string.IsNullOrWhiteSpace(value) || value.Trim().Equals("N/A", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Field rules shared by create and update. Returns an error message, or null when valid.
    /// - Device Type is required. Device Name is required, except where it is generated:
    ///   SIM Line "{Carrier} - {PhoneNumber}", USB Modem "{Carrier} Modem - {PhoneNumber}",
    ///   USB Flash "{Brand} {Capacity} Flash".
    /// - SIM Line and USB Modem: Carrier (Vodafone, Orange, Etisalat, WE) and an Egyptian mobile
    ///   number are required; the SIM serial is optional; the plan is checked by
    ///   <see cref="ValidateSimPlanAsync"/>. They have no hardware, screen or accessories (stored
    ///   empty). Every other type has no carrier, number or plan.
    /// - IMEI: required, 15 digits, for Mobile and USB Modem; optional but 15 digits for Tablet;
    ///   a SIM Line has none.
    /// - Mobile and Tablet: Brand and Model are required. USB Flash: Brand and Capacity (Storage).
    /// - Serial Number is required except for Bag, SIM Line, Mobile, USB Flash and USB Modem.
    /// - Laptop and Desktop need RAM, Storage and CPU; "N/A" does not count as filled for them.
    /// - Screen size, when given, is 7–100 inches with at most one decimal.
    /// - An accessory serial is kept only while its accessory is checked.
    /// </summary>
    private static string? ValidateDevice(CreateDeviceRequest request, out DeviceValues values)
    {
        values = new DeviceValues();

        var type = request.DeviceType?.Trim() ?? "";
        var isSimLine = DeviceIdentifiers.IsSimLine(type);
        var isUsbModem = DeviceIdentifiers.IsUsbModem(type);
        var isUsbFlash = DeviceIdentifiers.IsUsbFlash(type);
        var hasSim = isSimLine || isUsbModem;
        var name = request.DeviceName?.Trim() ?? "";

        if (name.Length == 0 && !hasSim && !isUsbFlash)
            return "Device name is required";

        if (type.Length == 0)
            return "Device type is required";

        values.DeviceType = type;
        values.IsSimLine = isSimLine;
        values.HasSim = hasSim;
        values.Serial = SerialNumbers.Normalize(request.SerialNumber);
        // A SIM Line has no IMEI.
        values.Imei = isSimLine ? null : DeviceIdentifiers.NormalizeImei(request.ImeiSerial);

        // Messages name the type as listed (e.g. "USB Modem"), whatever casing was sent.
        var typeName = isSimLine ? DeviceIdentifiers.SimLineType
            : isUsbModem ? DeviceIdentifiers.UsbModemType
            : isUsbFlash ? DeviceIdentifiers.UsbFlashType
            : DeviceIdentifiers.IsMobile(type) ? DeviceIdentifiers.MobileType
            : DeviceIdentifiers.IsTablet(type) ? DeviceIdentifiers.TabletType
            : type;

        if (hasSim)
        {
            if (string.IsNullOrWhiteSpace(request.SimCarrier))
                return $"Carrier is required for {typeName} devices";

            var carrier = DeviceIdentifiers.CanonicalCarrier(request.SimCarrier);
            if (carrier == null)
                return $"Carrier must be one of: {string.Join(", ", DeviceIdentifiers.SimCarriers)}";

            var phoneNumber = DeviceIdentifiers.NormalizePhoneNumber(request.PhoneNumber);
            if (phoneNumber == null)
                return $"Phone number is required for {typeName} devices";

            if (!DeviceIdentifiers.IsValidEgyptianMobile(phoneNumber))
                return "Phone number must be a valid Egyptian mobile number: 11 digits starting with 010, 011, 012 or 015";

            values.SimCarrier = carrier;
            values.PhoneNumber = phoneNumber;
        }

        if (DeviceIdentifiers.IsMobile(type) || DeviceIdentifiers.IsTablet(type))
        {
            if (IsMissing(request.Brand))
                return $"Brand is required for {typeName} devices";

            if (IsMissing(request.Model))
                return $"Model is required for {typeName} devices";
        }

        if (isUsbFlash)
        {
            if (IsMissing(request.Brand))
                return "Brand is required for USB Flash devices";

            if (IsMissing(request.Storage))
                return "Capacity is required for USB Flash devices";
        }

        var imeiRequired = DeviceIdentifiers.IsMobile(type) || isUsbModem;
        if (imeiRequired && values.Imei == null)
            return $"IMEI is required for {typeName} devices";

        if ((imeiRequired || DeviceIdentifiers.IsTablet(type)) && values.Imei != null && !DeviceIdentifiers.IsValidImei(values.Imei))
            return "IMEI must be exactly 15 digits";

        if (values.Imei?.Length > DeviceIdentifiers.ImeiMaxLength)
            return $"IMEI can be at most {DeviceIdentifiers.ImeiMaxLength} characters";

        if (!TypesWithoutSerial.Contains(type, StringComparer.OrdinalIgnoreCase) && values.Serial == null)
            return $"Serial number is required for {type} devices";

        values.DeviceName = name.Length > 0 ? name
            : isSimLine ? $"{values.SimCarrier} - {values.PhoneNumber}"
            : isUsbModem ? $"{values.SimCarrier} Modem - {values.PhoneNumber}"
            : $"{request.Brand!.Trim()} {request.Storage!.Trim()} Flash";

        // SIM Lines and USB Modems have no hardware, screen or accessories.
        if (hasSim)
            return null;

        if (TypesRequiringHardware.Contains(type, StringComparer.OrdinalIgnoreCase))
        {
            var missing = new List<string>();
            if (IsMissing(request.Ram)) missing.Add("RAM");
            if (IsMissing(request.Storage)) missing.Add("Storage");
            if (IsMissing(request.Cpu)) missing.Add("CPU");

            if (missing.Count > 0)
                return $"RAM, Storage and CPU are required for {type} devices (N/A is not accepted). Missing: {string.Join(", ", missing)}.";

            var osError = ReadOsInfo(request, values);
            if (osError != null)
                return osError;
        }

        var screenError = ParseScreenSize(request.ScreenSizeInches, out var screenSizeInches);
        if (screenError != null)
            return screenError;
        values.ScreenSizeInches = screenSizeInches;

        values.PrinterSerial = AccessorySerial(request.Printer, request.PrinterSerial);
        values.ScannerSerial = AccessorySerial(request.Scanner, request.ScannerSerial);
        values.HeadphoneSerial = AccessorySerial(request.Headphone, request.HeadphoneSerial);

        foreach (var (accessory, serial) in new[] { ("Printer", values.PrinterSerial), ("Scanner", values.ScannerSerial), ("Headphone", values.HeadphoneSerial) })
        {
            if (serial?.Length > DeviceIdentifiers.AccessorySerialMaxLength)
                return $"{accessory} serial number can be at most {DeviceIdentifiers.AccessorySerialMaxLength} characters";
        }

        return null;
    }

    /// <summary>
    /// The SIM plan of a validated request. Only a SIM Line or USB Modem has one (for other types
    /// it is cleared). The plan must belong to the device's carrier and be active, except that a
    /// device may keep the (now inactive) plan it already has. Returns an error message or null.
    /// </summary>
    private async Task<string?> ValidateSimPlanAsync(CreateDeviceRequest request, DeviceValues values, int? currentPlanId)
    {
        if (!values.HasSim || request.SimPlanId == null)
            return null;

        var plan = await _context.SimPlans.AsNoTracking().FirstOrDefaultAsync(x => x.Id == request.SimPlanId);
        if (plan == null)
            return "SIM plan not found";

        if (plan.Carrier != values.SimCarrier)
            return $"Plan {plan.Name} is not a {values.SimCarrier} plan";

        if (!plan.IsActive && plan.Id != currentPlanId)
            return $"Plan {plan.Name} is inactive and can't be chosen";

        values.SimPlanId = plan.Id;
        return null;
    }

    /// <summary>Trimmed serial while the accessory is checked; otherwise (or when empty) null.</summary>
    private static string? AccessorySerial(bool isChecked, string? serial) =>
        isChecked && !string.IsNullOrWhiteSpace(serial) ? serial.Trim() : null;

    /// <summary>Copies a validated request onto the device (create and update). Status and image are handled by the caller.</summary>
    private static void ApplyFields(Device device, CreateDeviceRequest request, DeviceValues values)
    {
        var simLine = values.IsSimLine;
        // SIM Lines and USB Modems have no hardware, screen or accessories.
        var noHardware = values.HasSim;

        device.DeviceName = values.DeviceName;
        device.DeviceType = values.DeviceType;
        device.Platform = string.IsNullOrWhiteSpace(request.Platform) ? values.DeviceType : request.Platform.Trim();
        device.SerialNumber = values.Serial;
        device.ImeiSerial = values.Imei;
        device.SimCarrier = values.SimCarrier;
        device.PhoneNumber = values.PhoneNumber;
        device.SimPlanId = values.SimPlanId;

        device.Brand = simLine ? "" : request.Brand?.Trim() ?? "";
        device.Model = simLine ? "" : request.Model?.Trim() ?? "";
        device.Ram = noHardware ? "" : request.Ram?.Trim() ?? "";
        device.Storage = noHardware ? "" : request.Storage?.Trim() ?? "";
        device.Storage1 = noHardware ? null : request.Storage1?.Trim();
        device.Storage2 = noHardware ? null : request.Storage2?.Trim();
        device.Cpu = noHardware ? null : request.Cpu?.Trim();
        device.Gpu = noHardware ? null : request.Gpu?.Trim();
        device.Screens = noHardware ? null : request.Screens;
        device.ScreenSizeInches = values.ScreenSizeInches;

        device.Printer = !noHardware && request.Printer;
        device.Scanner = !noHardware && request.Scanner;
        device.Headphone = !noHardware && request.Headphone;
        device.PrinterSerial = values.PrinterSerial;
        device.ScannerSerial = values.ScannerSerial;
        device.HeadphoneSerial = values.HeadphoneSerial;

        device.BranchId = request.BranchId;

        device.OsName = values.OsName;
        device.OsVersion = values.OsVersion;
        device.OsBuild = values.OsBuild;
        device.TpmVersion = values.TpmVersion;
        device.SecureBoot = values.SecureBoot;
        device.Win11Ready = values.Win11Ready;
        device.LastScanAt = values.LastScanAt;

        device.Notes = request.Notes?.Trim() ?? "";
        device.InternalNotes = request.InternalNotes?.Trim();
    }

    /// <summary>
    /// Parses the optional screen size. The form sends it as text and it is always read with
    /// a "." decimal separator, whatever the server's culture. Returns an error message or null.
    /// </summary>
    private static string? ParseScreenSize(string? text, out decimal? value)
    {
        value = null;

        if (string.IsNullOrWhiteSpace(text))
            return null;

        if (!decimal.TryParse(text.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var size))
            return "Screen size must be a number, e.g. 15.6";

        if (size < MinScreenSizeInches || size > MaxScreenSizeInches)
            return $"Screen size must be between {MinScreenSizeInches} and {MaxScreenSizeInches} inches";

        if (decimal.Round(size, 1) != size)
            return "Screen size can have at most one decimal, e.g. 15.6";

        value = size;
        return null;
    }

    /// <summary>
    /// Applies a status change without saving. Assigned can only be entered through
    /// Assignments; leaving Assigned closes the active assignment so both stay in sync.
    /// Returns an error message, or null on success.
    /// </summary>
    private async Task<string?> ApplyStatusChangeAsync(Device device, string newStatus)
    {
        if (newStatus == device.Status)
            return null;

        if (!DeviceStatuses.All.Contains(newStatus))
            return $"Status must be one of: {string.Join(", ", DeviceStatuses.Editable)}";

        if (newStatus == DeviceStatuses.Assigned)
            return "Use Assignments to assign a device to an employee.";

        if (device.Status == DeviceStatuses.Assigned)
        {
            var activeAssignment = await _context.Assignments
                .FirstOrDefaultAsync(x => x.DeviceId == device.Id && x.Status == AssignmentStatuses.Active);

            if (activeAssignment != null)
            {
                activeAssignment.Status = AssignmentStatuses.Returned;
                activeAssignment.ReturnedDate = DateTime.UtcNow;

                _audit.Log(
                    AuditActions.Return,
                    $"{device.AssignedUser?.FullName} ({device.AssignedUser?.EmployeeId})",
                    $"Returned {device.DeviceName} ({device.DeviceCode}) by changing its status to {newStatus}");
            }
        }

        device.Status = newStatus;
        device.AssignedUserId = null;

        return null;
    }

    /// <summary>The device that already uses <paramref name="serial"/> (normalized), other than the excluded one.</summary>
    private Task<Device?> FindSerialOwnerAsync(string? serial, int? excludeDeviceId) =>
        serial == null
            ? Task.FromResult<Device?>(null)
            : FindOwnerAsync(x => x.SerialNumber == serial, excludeDeviceId);

    /// <summary>Deleted devices included: they keep their serial, IMEI and phone number.</summary>
    private Task<Device?> FindOwnerAsync(Expression<Func<Device, bool>> match, int? excludeDeviceId) =>
        _context.Devices
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(match)
            .Where(x => excludeDeviceId == null || x.Id != excludeDeviceId)
            .FirstOrDefaultAsync();

    /// <summary>
    /// 409 when another device already has this serial, IMEI or phone number (all normalized),
    /// otherwise null.
    /// </summary>
    private async Task<IActionResult?> FindUniqueConflictAsync(DeviceValues values, int? excludeDeviceId)
    {
        var serialOwner = await FindSerialOwnerAsync(values.Serial, excludeDeviceId);
        if (serialOwner != null)
            return OwnerConflict(SerialNumbers.ConflictMessage(values.Serial!, serialOwner.DeviceCode, serialOwner.DeviceName), serialOwner);

        if (values.Imei != null)
        {
            var imeiOwner = await FindOwnerAsync(x => x.ImeiSerial == values.Imei, excludeDeviceId);
            if (imeiOwner != null)
                return OwnerConflict(DeviceIdentifiers.ImeiConflictMessage(values.Imei, imeiOwner.DeviceCode), imeiOwner);
        }

        if (values.PhoneNumber != null)
        {
            var phoneOwner = await FindOwnerAsync(x => x.PhoneNumber == values.PhoneNumber, excludeDeviceId);
            if (phoneOwner != null)
                return OwnerConflict(DeviceIdentifiers.PhoneNumberConflictMessage(values.PhoneNumber, phoneOwner.DeviceCode), phoneOwner);
        }

        return null;
    }

    /// <summary>The 409 for a taken identifier; when the owner is deleted, says so and that it can be restored.</summary>
    private ConflictObjectResult OwnerConflict(string message, Device owner) =>
        Conflict(new { message = owner.IsDeleted ? DeletedOwnerMessage(message) : message });

    /// <summary>"... already exists on DEV-0007, a deleted device. A SuperAdmin can restore it from Devices → Show deleted."</summary>
    public static string DeletedOwnerMessage(string message) =>
        $"{message}, a deleted device. A SuperAdmin can restore it from Devices → Show deleted.";

    /// <summary>
    /// Saves, turning a unique-index violation on the serial, IMEI or phone number (two requests
    /// racing past the pre-check) into the same 409 as the pre-check. Returns null on success.
    /// </summary>
    private async Task<IActionResult?> SaveCheckingUniqueAsync(DeviceValues values, int? excludeDeviceId)
    {
        try
        {
            await _context.SaveChangesAsync();
            return null;
        }
        catch (DbUpdateException ex) when (SerialNumbers.IsUniqueViolation(ex)
                                           || DeviceIdentifiers.IsUniqueViolation(ex, DeviceIdentifiers.ImeiIndexName)
                                           || DeviceIdentifiers.IsUniqueViolation(ex, DeviceIdentifiers.PhoneNumberIndexName))
        {
            var conflict = await FindUniqueConflictAsync(values, excludeDeviceId);
            if (conflict == null)
                throw;

            return conflict;
        }
    }

    private async Task<string?> SaveDeviceImageAsync(IFormFile? file)
    {
        if (file == null || file.Length == 0)
            return null;

        var allowedExtensions = new[] { ".jpg", ".jpeg", ".png", ".webp", ".gif", ".jfif" };
        var extension = Path.GetExtension(file.FileName).ToLowerInvariant();

        if (!allowedExtensions.Contains(extension))
            throw new ApiException(StatusCodes.Status400BadRequest, "Invalid image type");

        var webRoot = _environment.WebRootPath ?? Path.Combine(Directory.GetCurrentDirectory(), "wwwroot");
        var folder = Path.Combine(webRoot, "uploads", "devices");

        Directory.CreateDirectory(folder);

        var fileName = $"{Guid.NewGuid():N}{extension}";
        var filePath = Path.Combine(folder, fileName);

        await using var stream = new FileStream(filePath, FileMode.Create);
        await file.CopyToAsync(stream);

        var request = HttpContext.Request;
        return $"{request.Scheme}://{request.Host}/uploads/devices/{fileName}";
    }

    private static string GetInitials(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return "";

        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        if (parts.Length == 0)
            return "";

        var initials = string.Join("", parts.Select(x => x[0]));

        return initials.Length >= 2
            ? initials.Substring(0, 2).ToUpper()
            : initials.ToUpper();
    }
}