using AssetHub.Api.Data;
using AssetHub.Api.DTOs;
using AssetHub.Api.Infrastructure;
using AssetHub.Api.Models;
using AssetHub.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AssetHub.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class ReportsController : ControllerBase
{
    private readonly AppDbContext _context;

    public ReportsController(AppDbContext context)
    {
        _context = context;
    }

    /// <summary>
    /// ?range= ("This Year" or anything else for all time) and ?branchId= (0 = no branch) apply to
    /// every chart, except that the Windows 10 / 11 counts ignore the range: they describe the
    /// machines in use now, whenever they were added.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> GetReports([FromQuery] string range = "This Year", [FromQuery] int? branchId = null)
    {
        var branchDevices = BranchFilter.Devices(_context.Devices.AsNoTracking(), branchId);
        var devicesQuery = branchDevices;

        if (range == "This Year")
        {
            // Calendar year in Egypt, not in UTC.
            var (startUtc, endUtc) = AppTime.CurrentYearUtc();
            devicesQuery = devicesQuery.Where(x => x.CreatedAt >= startUtc && x.CreatedAt < endUtc);
        }

        var totalDevices = await devicesQuery.CountAsync();

        var assigned = await devicesQuery
            .CountAsync(x => x.Status == DeviceStatuses.Assigned);

        var available = await devicesQuery
            .CountAsync(x => x.Status == DeviceStatuses.Available);

        var maintenance = await devicesQuery
            .CountAsync(x => x.Status == DeviceStatuses.Maintenance);

        var inactiveLost = await devicesQuery
            .CountAsync(x => x.Status == DeviceStatuses.Inactive || x.Status == DeviceStatuses.Lost);

        var devicesPerType = await devicesQuery
            .GroupBy(x => string.IsNullOrWhiteSpace(x.DeviceType) ? "N/A" : x.DeviceType)
            .Select(x => new ReportChartItemDto
            {
                Name = x.Key,
                Value = x.Count()
            })
            .OrderByDescending(x => x.Value)
            .ToListAsync();

        var devicesPerDepartment = await devicesQuery
            .Include(x => x.AssignedUser)
            .Where(x => x.AssignedUser != null)
            .GroupBy(x => string.IsNullOrWhiteSpace(x.AssignedUser!.Department) ? "N/A" : x.AssignedUser!.Department)
            .Select(x => new ReportChartItemDto
            {
                Name = x.Key,
                Value = x.Count()
            })
            .OrderByDescending(x => x.Value)
            .ToListAsync();

        var windowsPerBranch = await WindowsPerBranchAsync(branchDevices);

        var response = new ReportsResponseDto
        {
            DevicesPerType = devicesPerType,
            DevicesPerDepartment = devicesPerDepartment,
            WindowsPerBranch = windowsPerBranch,
            WindowsTotals = new WindowsBranchRowDto
            {
                BranchName = "All branches",
                Windows10 = windowsPerBranch.Sum(x => x.Windows10),
                Windows10Ready = windowsPerBranch.Sum(x => x.Windows10Ready),
                Windows11 = windowsPerBranch.Sum(x => x.Windows11)
            },
            AvailabilityStatus = new AvailabilityStatusDto
            {
                TotalDevices = totalDevices,
                Assigned = assigned,
                Available = available,
                Maintenance = maintenance,
                InactiveLost = inactiveLost
            }
        };

        return Ok(response);
    }

    /// <summary>
    /// Windows 10 and Windows 11 machines (by OsName) per branch, with the Windows 10 ones the
    /// scan found ready to upgrade. Branches without either are left out; "No branch" is last.
    /// </summary>
    private static async Task<List<WindowsBranchRowDto>> WindowsPerBranchAsync(IQueryable<Device> devices)
    {
        var rows = await devices
            .Where(x => x.OsName != null && (x.OsName.Contains(OsInfo.Windows10) || x.OsName.Contains(OsInfo.Windows11)))
            .GroupBy(x => new { x.BranchId, BranchName = x.Branch == null ? null : x.Branch.Name, BranchCode = x.Branch == null ? null : x.Branch.Code })
            .Select(g => new WindowsBranchRowDto
            {
                BranchId = g.Key.BranchId,
                BranchName = g.Key.BranchName ?? "No branch",
                BranchCode = g.Key.BranchCode,
                // "Windows 11" is checked first, so a name can't count twice.
                Windows11 = g.Count(x => x.OsName!.Contains(OsInfo.Windows11)),
                Windows10 = g.Count(x => !x.OsName!.Contains(OsInfo.Windows11) && x.OsName!.Contains(OsInfo.Windows10)),
                Windows10Ready = g.Count(x => !x.OsName!.Contains(OsInfo.Windows11) && x.OsName!.Contains(OsInfo.Windows10) && x.Win11Ready == true)
            })
            .ToListAsync();

        return rows
            .OrderBy(x => x.BranchId == null)
            .ThenBy(x => x.BranchName)
            .ToList();
    }
}