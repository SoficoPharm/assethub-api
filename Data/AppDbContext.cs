using AssetHub.Api.Models;
using AssetHub.Models;
using AssetHub.Api.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace AssetHub.Api.Data;

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<Device> Devices => Set<Device>();
    public DbSet<Assignment> Assignments => Set<Assignment>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<Department> Departments { get; set; }
    public DbSet<DeviceType> DeviceTypes { get; set; }
    public DbSet<SystemUser> SystemUsers { get; set; }
    public DbSet<SimPlan> SimPlans => Set<SimPlan>();
    public DbSet<Branch> Branches => Set<Branch>();
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Device>()
            .HasIndex(x => x.DeviceCode)
            .IsUnique();

        // Devices without a serial (NULL) are allowed; any non-null serial must be unique.
        // Values are stored normalized (trimmed, upper case) by DevicesController.
        modelBuilder.Entity<Device>()
            .HasIndex(x => x.SerialNumber)
            .IsUnique()
            .HasDatabaseName(SerialNumbers.UniqueIndexName)
            .HasFilter("[SerialNumber] IS NOT NULL");

        modelBuilder.Entity<Device>()
            .Property(x => x.ScreenSizeInches)
            .HasPrecision(4, 1);

        // IMEI (stored without whitespace) and SIM phone number (digits only) are unique when set.
        modelBuilder.Entity<Device>()
            .Property(x => x.ImeiSerial)
            .HasMaxLength(DeviceIdentifiers.ImeiMaxLength);

        modelBuilder.Entity<Device>()
            .HasIndex(x => x.ImeiSerial)
            .IsUnique()
            .HasDatabaseName(DeviceIdentifiers.ImeiIndexName)
            .HasFilter("[ImeiSerial] IS NOT NULL");

        modelBuilder.Entity<Device>()
            .Property(x => x.PhoneNumber)
            .HasMaxLength(20);

        modelBuilder.Entity<Device>()
            .HasIndex(x => x.PhoneNumber)
            .IsUnique()
            .HasDatabaseName(DeviceIdentifiers.PhoneNumberIndexName)
            .HasFilter("[PhoneNumber] IS NOT NULL");

        modelBuilder.Entity<Device>().Property(x => x.SimCarrier).HasMaxLength(50);
        modelBuilder.Entity<Device>().Property(x => x.PrinterSerial).HasMaxLength(DeviceIdentifiers.AccessorySerialMaxLength);
        modelBuilder.Entity<Device>().Property(x => x.ScannerSerial).HasMaxLength(DeviceIdentifiers.AccessorySerialMaxLength);
        modelBuilder.Entity<Device>().Property(x => x.HeadphoneSerial).HasMaxLength(DeviceIdentifiers.AccessorySerialMaxLength);

        // SIM plans: name unique per carrier (the database collation is case-insensitive,
        // and the API checks ignoring case too).
        modelBuilder.Entity<SimPlan>(plan =>
        {
            plan.Property(x => x.Name).HasMaxLength(100);
            plan.Property(x => x.Carrier).HasMaxLength(50);
            plan.Property(x => x.PlanType).HasMaxLength(20);
            plan.Property(x => x.Details).HasMaxLength(1000);
            // DB default 1; true is the "not set" value, so an explicit false is still written.
            plan.Property(x => x.IsActive).HasDefaultValue(true).HasSentinel(true);
            plan.HasIndex(x => new { x.Carrier, x.Name }).IsUnique();
        });

        // A plan in use can't be deleted (the API answers 409 first; the FK is the backstop).
        modelBuilder.Entity<Device>()
            .HasOne(x => x.SimPlan)
            .WithMany()
            .HasForeignKey(x => x.SimPlanId)
            .OnDelete(DeleteBehavior.NoAction);

        // Soft delete: deleted devices are hidden from every query (lists, dashboard, reports,
        // assign, plan and branch counts). Code that must see them (unique checks, code
        // generation, restore, history) uses IgnoreQueryFilters(). The unique indexes above are
        // not filtered on IsDeleted, so a deleted device keeps its serial, IMEI and phone number.
        modelBuilder.Entity<Device>(device =>
        {
            device.HasQueryFilter(x => !x.IsDeleted);
            device.Property(x => x.DeletedBy).HasMaxLength(200);

            device.Property(x => x.OsName).HasMaxLength(200);
            device.Property(x => x.OsVersion).HasMaxLength(50);
            device.Property(x => x.OsBuild).HasMaxLength(50);
            device.Property(x => x.TpmVersion).HasMaxLength(50);

            device.HasOne(x => x.Branch)
                .WithMany()
                .HasForeignKey(x => x.BranchId)
                .OnDelete(DeleteBehavior.NoAction);
        });

        modelBuilder.Entity<AppUser>()
            .HasOne(x => x.Branch)
            .WithMany()
            .HasForeignKey(x => x.BranchId)
            .OnDelete(DeleteBehavior.NoAction);

        // Branches: name and code unique (the collation is case-insensitive; codes are stored upper-case).
        modelBuilder.Entity<Branch>(branch =>
        {
            branch.Property(x => x.Name).HasMaxLength(Branch.NameMaxLength);
            branch.Property(x => x.Code).HasMaxLength(Branch.CodeMaxLength);
            branch.Property(x => x.Address).HasMaxLength(Branch.AddressMaxLength);
            branch.Property(x => x.IsActive).HasDefaultValue(true).HasSentinel(true);
            branch.HasIndex(x => x.Name).IsUnique();
            branch.HasIndex(x => x.Code).IsUnique();
        });

        modelBuilder.Entity<SystemUser>()
            .HasIndex(x => x.UserName)
            .IsUnique();

        modelBuilder.Entity<Assignment>()
            .HasOne(x => x.User)
            .WithMany()
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Restrict);

        modelBuilder.Entity<Assignment>()
            .HasOne(x => x.Device)
            .WithMany()
            .HasForeignKey(x => x.DeviceId)
            .OnDelete(DeleteBehavior.Restrict);

        // All timestamps are stored in UTC. SQL Server's datetime2 has no kind, so mark
        // values read back as UTC; JSON then serializes them with a trailing "Z".
        var utcConverter = new ValueConverter<DateTime, DateTime>(
            v => v,
            v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

        foreach (var property in modelBuilder.Model.GetEntityTypes()
                     .SelectMany(t => t.GetProperties())
                     .Where(p => p.ClrType == typeof(DateTime) || p.ClrType == typeof(DateTime?)))
        {
            property.SetValueConverter(utcConverter);
        }
    }
}