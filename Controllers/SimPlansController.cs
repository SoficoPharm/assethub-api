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
public class SimPlansController : ControllerBase
{
    public const int NameMaxLength = 100;
    public const int DetailsMaxLength = 1000;

    private readonly AppDbContext _context;
    private readonly AuditService _audit;

    public SimPlansController(AppDbContext context, AuditService audit)
    {
        _context = context;
        _audit = audit;
    }

    /// <summary>All plans, or one carrier's plans with ?carrier=.</summary>
    [HttpGet]
    public async Task<IActionResult> GetSimPlans([FromQuery] string? carrier)
    {
        var query = _context.SimPlans.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(carrier))
        {
            var filter = carrier.Trim();
            query = query.Where(x => x.Carrier == filter);
        }

        var plans = await ToDtos(query.OrderBy(x => x.Carrier).ThenBy(x => x.Name)).ToListAsync();

        return Ok(plans);
    }

    [HttpGet("{id:int}")]
    public async Task<IActionResult> GetSimPlan(int id)
    {
        var plan = await ToDtos(_context.SimPlans.AsNoTracking().Where(x => x.Id == id)).FirstOrDefaultAsync();

        return plan == null ? NotFound(new { message = "SIM plan not found" }) : Ok(plan);
    }

    [Authorize(Policy = Policies.CanCreateOrEdit)]
    [HttpPost]
    public async Task<IActionResult> CreateSimPlan([FromBody] SaveSimPlanRequest request)
    {
        var error = Validate(request, out var name, out var carrier, out var planType, out var details);
        if (error != null)
            return BadRequest(new { message = error });

        if (await NameTakenAsync(name, carrier, excludeId: null))
            return DuplicateName(name, carrier);

        var plan = new SimPlan
        {
            Name = name,
            Carrier = carrier,
            PlanType = planType,
            Details = details,
            IsActive = request.IsActive ?? true,
            CreatedAt = DateTime.UtcNow
        };

        _context.SimPlans.Add(plan);

        _audit.Log(AuditActions.Create, $"{plan.Name} ({plan.Carrier})", $"Created SIM plan {plan.Name} ({plan.Carrier}, {plan.PlanType})");

        if (!await TrySaveAsync())
            return DuplicateName(name, carrier);

        return Ok(await ToDtos(_context.SimPlans.AsNoTracking().Where(x => x.Id == plan.Id)).SingleAsync());
    }

    [Authorize(Policy = Policies.CanCreateOrEdit)]
    [HttpPut("{id:int}")]
    public async Task<IActionResult> UpdateSimPlan(int id, [FromBody] SaveSimPlanRequest request)
    {
        var plan = await _context.SimPlans.FindAsync(id);

        if (plan == null)
            return NotFound(new { message = "SIM plan not found" });

        var error = Validate(request, out var name, out var carrier, out var planType, out var details);
        if (error != null)
            return BadRequest(new { message = error });

        if (await NameTakenAsync(name, carrier, excludeId: id))
            return DuplicateName(name, carrier);

        // SIMs must stay on a plan of their own carrier.
        if (carrier != plan.Carrier)
        {
            var used = await UsageAsync(id);
            if (used != null)
                return Conflict(new { message = $"This plan is used by {used}, so its carrier can't be changed." });
        }

        var oldName = plan.Name;

        plan.Name = name;
        plan.Carrier = carrier;
        plan.PlanType = planType;
        plan.Details = details;
        plan.IsActive = request.IsActive ?? plan.IsActive;

        _audit.Log(AuditActions.Update, $"{plan.Name} ({plan.Carrier})",
            oldName == plan.Name
                ? $"Updated SIM plan {plan.Name} ({(plan.IsActive ? "active" : "inactive")})"
                : $"Updated SIM plan {oldName} to {plan.Name} ({(plan.IsActive ? "active" : "inactive")})");

        if (!await TrySaveAsync())
            return DuplicateName(name, carrier);

        return Ok(new { message = "SIM plan updated successfully" });
    }

    [Authorize(Policy = Policies.CanDelete)]
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> DeleteSimPlan(int id)
    {
        var plan = await _context.SimPlans.FindAsync(id);

        if (plan == null)
            return NotFound(new { message = "SIM plan not found" });

        var used = await UsageAsync(id);
        if (used != null)
            return Conflict(new { message = $"This plan is used by {used}. Deactivate it instead." });

        _context.SimPlans.Remove(plan);

        _audit.Log(AuditActions.Delete, $"{plan.Name} ({plan.Carrier})", $"Deleted SIM plan {plan.Name} ({plan.Carrier})");

        await _context.SaveChangesAsync();

        return Ok(new { message = "SIM plan deleted successfully" });
    }

    /// <summary>Returns an error message, or null with the trimmed / canonical values.</summary>
    private static string? Validate(SaveSimPlanRequest request, out string name, out string carrier, out string planType, out string? details)
    {
        name = request.Name?.Trim() ?? "";
        carrier = DeviceIdentifiers.CanonicalCarrier(request.Carrier) ?? "";
        planType = SimPlanTypes.Canonical(request.PlanType) ?? "";
        details = string.IsNullOrWhiteSpace(request.Details) ? null : request.Details.Trim();

        if (name.Length == 0)
            return "Plan name is required";

        if (name.Length > NameMaxLength)
            return $"Plan name can be at most {NameMaxLength} characters";

        if (string.IsNullOrWhiteSpace(request.Carrier))
            return "Carrier is required";

        if (carrier.Length == 0)
            return $"Carrier must be one of: {string.Join(", ", DeviceIdentifiers.SimCarriers)}";

        if (string.IsNullOrWhiteSpace(request.PlanType))
            return "Plan type is required";

        if (planType.Length == 0)
            return $"Plan type must be one of: {string.Join(", ", SimPlanTypes.All)}";

        if (details?.Length > DetailsMaxLength)
            return $"Details can be at most {DetailsMaxLength} characters";

        return null;
    }

    private Task<bool> NameTakenAsync(string name, string carrier, int? excludeId)
    {
        var lower = name.ToLower();
        return _context.SimPlans.AnyAsync(x =>
            x.Carrier == carrier && x.Name.ToLower() == lower && (excludeId == null || x.Id != excludeId));
    }

    /// <summary>Saves; false when the per-carrier unique name index rejected it (two saves raced past the pre-check).</summary>
    private async Task<bool> TrySaveAsync()
    {
        try
        {
            await _context.SaveChangesAsync();
            return true;
        }
        catch (DbUpdateException ex) when (DeviceIdentifiers.IsUniqueViolation(ex, UniqueNameIndex))
        {
            return false;
        }
    }

    private const string UniqueNameIndex = "IX_SimPlans_Carrier_Name";

    private ConflictObjectResult DuplicateName(string name, string carrier) =>
        Conflict(new { message = $"Plan {name} already exists for {carrier}" });

    /// <summary>
    /// "3 SIM lines" or "3 SIM lines (1 of them deleted)", or null when no device uses the plan.
    /// Deleted devices keep their plan (and could be restored), so they count too.
    /// </summary>
    private async Task<string?> UsageAsync(int planId)
    {
        var counts = await _context.Devices
            .IgnoreQueryFilters()
            .Where(x => x.SimPlanId == planId)
            .GroupBy(x => x.IsDeleted)
            .Select(g => new { Deleted = g.Key, Count = g.Count() })
            .ToListAsync();

        var total = counts.Sum(x => x.Count);
        if (total == 0)
            return null;

        var deleted = counts.Where(x => x.Deleted).Sum(x => x.Count);
        return deleted == 0 ? $"{total} SIM lines" : $"{total} SIM lines ({deleted} of them deleted)";
    }

    private IQueryable<SimPlanDto> ToDtos(IQueryable<SimPlan> plans) =>
        plans.Select(x => new SimPlanDto
        {
            Id = x.Id,
            Name = x.Name,
            Carrier = x.Carrier,
            PlanType = x.PlanType,
            Details = x.Details,
            IsActive = x.IsActive,
            CreatedAt = x.CreatedAt,
            SimLinesCount = _context.Devices.Count(d => d.SimPlanId == x.Id)
        });
}
