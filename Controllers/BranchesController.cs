using System.Text.RegularExpressions;
using AssetHub.Api.Authorization;
using AssetHub.Api.Data;
using AssetHub.Api.DTOs;
using AssetHub.Api.Models;
using AssetHub.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AssetHub.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public partial class BranchesController : ControllerBase
{
    private const string NameIndex = "IX_Branches_Name";
    private const string CodeIndex = "IX_Branches_Code";

    private readonly AppDbContext _context;
    private readonly AuditService _audit;

    public BranchesController(AppDbContext context, AuditService audit)
    {
        _context = context;
        _audit = audit;
    }

    [HttpGet]
    public async Task<IActionResult> GetBranches()
    {
        var branches = await ToDtos(_context.Branches.AsNoTracking().OrderBy(x => x.Name)).ToListAsync();

        return Ok(branches);
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> GetBranch(int id)
    {
        var branch = await ToDtos(_context.Branches.AsNoTracking().Where(x => x.Id == id)).FirstOrDefaultAsync();

        return branch == null ? NotFound(new { message = "Branch not found" }) : Ok(branch);
    }

    [Authorize(Policy = Policies.CanCreateOrEdit)]
    [HttpPost]
    public async Task<IActionResult> CreateBranch([FromBody] SaveBranchRequest request)
    {
        var error = Validate(request, out var name, out var code, out var address);
        if (error != null)
            return BadRequest(new { message = error });

        var conflict = await FindConflictAsync(name, code, excludeId: null);
        if (conflict != null)
            return conflict;

        var branch = new Branch
        {
            Name = name,
            Code = code,
            Address = address,
            IsActive = request.IsActive ?? true,
            CreatedAt = DateTime.UtcNow
        };

        _context.Branches.Add(branch);

        _audit.Log(AuditActions.Create, $"{branch.Name} ({branch.Code})", $"Created branch {branch.Name} ({branch.Code})");

        var raceConflict = await TrySaveAsync(name, code, excludeId: null);
        if (raceConflict != null)
            return raceConflict;

        return Ok(await ToDtos(_context.Branches.AsNoTracking().Where(x => x.Id == branch.Id)).SingleAsync());
    }

    [Authorize(Policy = Policies.CanCreateOrEdit)]
    [HttpPut("{id:int}")]
    public async Task<IActionResult> UpdateBranch(int id, [FromBody] SaveBranchRequest request)
    {
        var branch = await _context.Branches.FindAsync(id);

        if (branch == null)
            return NotFound(new { message = "Branch not found" });

        var error = Validate(request, out var name, out var code, out var address);
        if (error != null)
            return BadRequest(new { message = error });

        var conflict = await FindConflictAsync(name, code, excludeId: id);
        if (conflict != null)
            return conflict;

        var old = $"{branch.Name} ({branch.Code})";

        branch.Name = name;
        branch.Code = code;
        branch.Address = address;
        branch.IsActive = request.IsActive ?? branch.IsActive;

        var current = $"{branch.Name} ({branch.Code})";
        var state = branch.IsActive ? "active" : "inactive";

        _audit.Log(AuditActions.Update, current,
            old == current ? $"Updated branch {current} ({state})" : $"Updated branch {old} to {current} ({state})");

        var raceConflict = await TrySaveAsync(name, code, excludeId: id);
        if (raceConflict != null)
            return raceConflict;

        return Ok(new { message = "Branch updated successfully" });
    }

    [Authorize(Policy = Policies.CanDelete)]
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> DeleteBranch(int id)
    {
        var branch = await _context.Branches.FindAsync(id);

        if (branch == null)
            return NotFound(new { message = "Branch not found" });

        // Deleted devices still reference the branch (and could be restored), so they count too.
        var devices = await _context.Devices.IgnoreQueryFilters().CountAsync(x => x.BranchId == id);
        var employees = await _context.Users.CountAsync(x => x.BranchId == id);

        if (devices > 0 || employees > 0)
        {
            var uses = new List<string>();
            if (devices > 0) uses.Add(Plural(devices, "device"));
            if (employees > 0) uses.Add(Plural(employees, "employee"));

            return Conflict(new { message = $"This branch is used by {string.Join(" and ", uses)}. Deactivate it instead." });
        }

        _context.Branches.Remove(branch);

        _audit.Log(AuditActions.Delete, $"{branch.Name} ({branch.Code})", $"Deleted branch {branch.Name} ({branch.Code})");

        await _context.SaveChangesAsync();

        return Ok(new { message = "Branch deleted successfully" });
    }

    private static string Plural(int count, string noun) => count == 1 ? $"1 {noun}" : $"{count} {noun}s";

    /// <summary>Returns an error message, or null with the trimmed values (code upper-cased).</summary>
    private static string? Validate(SaveBranchRequest request, out string name, out string code, out string? address)
    {
        name = request.Name?.Trim() ?? "";
        code = request.Code?.Trim().ToUpperInvariant() ?? "";
        address = string.IsNullOrWhiteSpace(request.Address) ? null : request.Address.Trim();

        if (name.Length == 0)
            return "Branch name is required";

        if (name.Length > Branch.NameMaxLength)
            return $"Branch name can be at most {Branch.NameMaxLength} characters";

        if (code.Length == 0)
            return "Branch code is required";

        if (code.Length > Branch.CodeMaxLength)
            return $"Branch code can be at most {Branch.CodeMaxLength} characters";

        if (!CodeRegex().IsMatch(code))
            return "Branch code can only contain letters and digits, e.g. HQ or GIZA";

        if (address?.Length > Branch.AddressMaxLength)
            return $"Address can be at most {Branch.AddressMaxLength} characters";

        return null;
    }

    /// <summary>409 when another branch has this name (ignoring case) or code.</summary>
    private async Task<IActionResult?> FindConflictAsync(string name, string code, int? excludeId)
    {
        var lowerName = name.ToLower();
        if (await _context.Branches.AnyAsync(x => x.Name.ToLower() == lowerName && (excludeId == null || x.Id != excludeId)))
            return Conflict(new { message = $"Branch {name} already exists" });

        if (await _context.Branches.AnyAsync(x => x.Code == code && (excludeId == null || x.Id != excludeId)))
            return Conflict(new { message = $"Branch code {code} already exists" });

        return null;
    }

    /// <summary>Saves; on a unique-index violation (two saves raced past the pre-check) returns the same 409.</summary>
    private async Task<IActionResult?> TrySaveAsync(string name, string code, int? excludeId)
    {
        try
        {
            await _context.SaveChangesAsync();
            return null;
        }
        catch (DbUpdateException ex) when (DeviceIdentifiers.IsUniqueViolation(ex, NameIndex) || DeviceIdentifiers.IsUniqueViolation(ex, CodeIndex))
        {
            var conflict = await FindConflictAsync(name, code, excludeId);
            if (conflict == null)
                throw;

            return conflict;
        }
    }

    private IQueryable<BranchDto> ToDtos(IQueryable<Branch> branches) =>
        branches.Select(x => new BranchDto
        {
            Id = x.Id,
            Name = x.Name,
            Code = x.Code,
            Address = x.Address,
            IsActive = x.IsActive,
            CreatedAt = x.CreatedAt,
            DevicesCount = _context.Devices.Count(d => d.BranchId == x.Id),
            EmployeesCount = _context.Users.Count(u => u.BranchId == x.Id)
        });

    [GeneratedRegex("^[A-Z0-9]+$")]
    private static partial Regex CodeRegex();
}
