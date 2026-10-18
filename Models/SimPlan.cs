namespace AssetHub.Api.Models;

/// <summary>A carrier's SIM plan, chosen on SIM Line devices (Devices.SimPlanId).</summary>
public class SimPlan
{
    public int Id { get; set; }

    /// <summary>Unique per carrier, ignoring case.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>One of DeviceIdentifiers.SimCarriers.</summary>
    public string Carrier { get; set; } = string.Empty;

    /// <summary>One of SimPlanTypes.All.</summary>
    public string PlanType { get; set; } = string.Empty;

    public string? Details { get; set; }

    /// <summary>Inactive plans can't be chosen for a SIM, but SIMs that already have one keep it.</summary>
    public bool IsActive { get; set; } = true;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public static class SimPlanTypes
{
    public const string Voice = "Voice";
    public const string Data = "Data";
    public const string VoiceAndData = "Voice & Data";

    public static readonly string[] All = { Voice, Data, VoiceAndData };

    /// <summary>The type as listed in <see cref="All"/> (any casing accepted), or null if not one of them.</summary>
    public static string? Canonical(string? planType) =>
        All.FirstOrDefault(x => string.Equals(x, planType?.Trim(), StringComparison.OrdinalIgnoreCase));
}
