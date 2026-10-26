namespace AssetHub.Api.Models;

/// <summary>A company site (HQ, GIZA, ...). Devices and employees may belong to one (Devices.BranchId, Users.BranchId).</summary>
public class Branch
{
    public const int NameMaxLength = 100;
    public const int CodeMaxLength = 10;
    public const int AddressMaxLength = 500;

    public int Id { get; set; }

    /// <summary>Unique, ignoring case.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Unique short code, stored upper-case (letters and digits), e.g. HQ, GIZA, NAG.</summary>
    public string Code { get; set; } = string.Empty;

    public string? Address { get; set; }

    /// <summary>Inactive branches can't be chosen, but devices and employees that already have one keep it.</summary>
    public bool IsActive { get; set; } = true;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
