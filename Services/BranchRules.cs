using AssetHub.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace AssetHub.Api.Services;

/// <summary>The branch chosen on a device or employee form.</summary>
public static class BranchRules
{
    /// <summary>
    /// The branch must exist and be active, except that a record may keep the (now inactive)
    /// branch it already has. Null means no branch. Returns an error message, or null when valid.
    /// </summary>
    public static async Task<string?> ValidateAsync(AppDbContext context, int? branchId, int? currentBranchId)
    {
        if (branchId == null)
            return null;

        var branch = await context.Branches.AsNoTracking().FirstOrDefaultAsync(x => x.Id == branchId);
        if (branch == null)
            return "Branch not found";

        if (!branch.IsActive && branch.Id != currentBranchId)
            return $"Branch {branch.Name} is inactive and can't be chosen";

        return null;
    }
}
