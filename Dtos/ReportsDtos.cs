namespace AssetHub.Api.DTOs;

public class ReportsResponseDto
{
    public List<ReportChartItemDto> DevicesPerType { get; set; } = new();
    public List<ReportChartItemDto> DevicesPerDepartment { get; set; } = new();
    public AvailabilityStatusDto AvailabilityStatus { get; set; } = new();
    /// <summary>Not limited by the date range.</summary>
    public List<WindowsBranchRowDto> WindowsPerBranch { get; set; } = new();
    public WindowsBranchRowDto WindowsTotals { get; set; } = new();
}

public class WindowsBranchRowDto
{
    /// <summary>Null for devices with no branch (and for the totals row).</summary>
    public int? BranchId { get; set; }
    public string BranchName { get; set; } = string.Empty;
    public string? BranchCode { get; set; }
    public int Windows10 { get; set; }
    /// <summary>Windows 10 machines whose last scan says they can upgrade to Windows 11.</summary>
    public int Windows10Ready { get; set; }
    public int Windows11 { get; set; }
}

public class ReportChartItemDto
{
    public string Name { get; set; } = string.Empty;
    public int Value { get; set; }
}

public class AvailabilityStatusDto
{
    public int TotalDevices { get; set; }
    public int Assigned { get; set; }
    public int Available { get; set; }
    public int Maintenance { get; set; }
    public int InactiveLost { get; set; }
}