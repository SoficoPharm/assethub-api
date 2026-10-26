using AssetHub.Api.Models;

namespace AssetHub.Api.Services;

/// <summary>The ?branchId= filter of the dashboard and reports: null = all, 0 = no branch, otherwise that branch.</summary>
public static class BranchFilter
{
    public const int NoBranch = 0;

    public static IQueryable<Device> Devices(IQueryable<Device> devices, int? branchId) =>
        branchId switch
        {
            null => devices,
            NoBranch => devices.Where(x => x.BranchId == null),
            _ => devices.Where(x => x.BranchId == branchId)
        };

    public static IQueryable<AppUser> Employees(IQueryable<AppUser> employees, int? branchId) =>
        branchId switch
        {
            null => employees,
            NoBranch => employees.Where(x => x.BranchId == null),
            _ => employees.Where(x => x.BranchId == branchId)
        };
}
