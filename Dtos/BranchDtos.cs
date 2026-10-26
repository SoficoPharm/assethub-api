namespace AssetHub.Api.DTOs;

public class BranchDto
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Code { get; set; } = string.Empty;
    public string? Address { get; set; }
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }
    /// <summary>Devices in this branch (deleted devices not counted).</summary>
    public int DevicesCount { get; set; }
    public int EmployeesCount { get; set; }
}

/// <summary>Body of POST and PUT /api/Branches.</summary>
public class SaveBranchRequest
{
    public string? Name { get; set; }
    public string? Code { get; set; }
    public string? Address { get; set; }
    /// <summary>Defaults to true on create; on update, null keeps the current value.</summary>
    public bool? IsActive { get; set; }
}
