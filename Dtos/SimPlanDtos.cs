namespace AssetHub.Api.DTOs;

public class SimPlanDto
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Carrier { get; set; } = string.Empty;
    public string PlanType { get; set; } = string.Empty;
    public string? Details { get; set; }
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }
    /// <summary>SIM Line devices that use this plan.</summary>
    public int SimLinesCount { get; set; }
}

/// <summary>Body of POST and PUT /api/SimPlans.</summary>
public class SaveSimPlanRequest
{
    public string? Name { get; set; }
    public string? Carrier { get; set; }
    public string? PlanType { get; set; }
    public string? Details { get; set; }
    /// <summary>Defaults to true on create; on update, null keeps the current value.</summary>
    public bool? IsActive { get; set; }
}
