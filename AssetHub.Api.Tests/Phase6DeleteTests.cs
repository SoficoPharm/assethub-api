using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace AssetHub.Api.Tests;

internal static class Phase6Api
{
    /// <summary>The seeded SuperAdmin's full name, written as DeletedBy and as the audit actor.</summary>
    public const string SuperAdminDisplayName = "Super Admin";

    /// <summary>Creates a device from the form and returns its code.</summary>
    public static async Task<string> CreateDeviceAsync(HttpClient client, MultipartFormDataContent? form = null) =>
        await TestApi.ReadAsync<string>(await client.PostAsync("/api/Devices", form ?? TestApi.DeviceForm("Bag")), "deviceCode");

    public static async Task<int> CreateEmployeeAsync(HttpClient client, string fullName = "Employee", int? branchId = null)
    {
        var form = TestApi.EmployeeForm(fullName, "");
        if (branchId != null) form.Add(new StringContent(branchId.ToString()!), "BranchId");
        return await TestApi.ReadAsync<int>(await client.PostAsync("/api/Users", form), "id");
    }

    public static async Task<int> DeviceIdAsync(ApiFactory factory, string code)
    {
        await using var db = factory.CreateDbContext();
        return await db.Devices.IgnoreQueryFilters().Where(x => x.DeviceCode == code).Select(x => x.Id).SingleAsync();
    }

    /// <summary>Assigns the device and returns the assignment id.</summary>
    public static async Task<int> AssignAsync(HttpClient client, ApiFactory factory, string code, int employeeId)
    {
        var deviceId = await DeviceIdAsync(factory, code);
        var response = await client.PostAsJsonAsync("/api/Assignments", new { userId = employeeId, deviceId });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        await using var db = factory.CreateDbContext();
        return await db.Assignments.Where(x => x.DeviceId == deviceId).OrderByDescending(x => x.Id).Select(x => x.Id).FirstAsync();
    }

    public static Task<HttpResponseMessage> BulkDeleteAsync(HttpClient client, params string[] codes) =>
        client.PostAsJsonAsync("/api/Devices/bulk-delete", new { codes });

    public static async Task<List<Dictionary<string, JsonElement>>> ListAsync(HttpClient client, string url = "/api/Devices") =>
        (await client.GetFromJsonAsync<List<Dictionary<string, JsonElement>>>(url))!;

    public static async Task<bool> ListedAsync(HttpClient client, string code, string url = "/api/Devices") =>
        (await ListAsync(client, url)).Any(x => x["code"].GetString() == code);

    /// <summary>Creates a branch and returns its id.</summary>
    public static async Task<int> CreateBranchAsync(HttpClient client, string? code = null, bool isActive = true, string? name = null)
    {
        code ??= "B" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var response = await client.PostAsJsonAsync("/api/Branches", new { name = name ?? TestApi.Unique("Branch "), code, address = "", isActive });
        return await TestApi.ReadAsync<int>(response, "id");
    }

    public static MultipartFormDataContent WithBranch(MultipartFormDataContent form, int? branchId)
    {
        form.Add(new StringContent(branchId?.ToString() ?? ""), "BranchId");
        return form;
    }
}

[Collection(ApiCollection.Name)]
public class SoftDeleteTests
{
    private readonly ApiFactory _factory;

    public SoftDeleteTests(ApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Delete_SetsTheDeletedColumns_AndHidesTheDeviceEverywhere()
    {
        var client = await _factory.CreateClientAsync();
        var branchId = await Phase6Api.CreateBranchAsync(client);
        var code = await Phase6Api.CreateDeviceAsync(client, Phase6Api.WithBranch(TestApi.DeviceForm("Bag"), branchId));

        var response = await client.DeleteAsync($"/api/Devices/by-code/{code}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await using (var db = _factory.CreateDbContext())
        {
            var device = await db.Devices.IgnoreQueryFilters().SingleAsync(x => x.DeviceCode == code);
            Assert.True(device.IsDeleted);
            Assert.NotNull(device.DeletedAt);
            Assert.True((DateTime.UtcNow - device.DeletedAt!.Value).Duration() < TimeSpan.FromMinutes(5));
            Assert.Equal(Phase6Api.SuperAdminDisplayName, device.DeletedBy);
        }

        Assert.False(await Phase6Api.ListedAsync(client, code));
        Assert.False(await Phase6Api.ListedAsync(client, code, "/api/Devices/available"));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/Devices/by-code/{code}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsync($"/api/Devices/by-code/{code}", TestApi.DeviceForm("Bag"))).StatusCode);

        var dashboard = await client.GetFromJsonAsync<JsonElement>($"/api/Dashboard?branchId={branchId}");
        Assert.Equal("0", dashboard.GetProperty("statCards")[0].GetProperty("value").GetString());

        var reports = await client.GetFromJsonAsync<JsonElement>($"/api/Reports?range=All&branchId={branchId}");
        Assert.Equal(0, reports.GetProperty("availabilityStatus").GetProperty("totalDevices").GetInt32());

        var branch = await client.GetFromJsonAsync<JsonElement>($"/api/Branches/{branchId}");
        Assert.Equal(0, branch.GetProperty("devicesCount").GetInt32());
    }

    [Fact]
    public async Task DeletedDevice_CantBeAssigned()
    {
        var client = await _factory.CreateClientAsync();
        var code = await Phase6Api.CreateDeviceAsync(client);
        var employeeId = await Phase6Api.CreateEmployeeAsync(client);
        await client.DeleteAsync($"/api/Devices/by-code/{code}");

        var response = await client.PostAsJsonAsync("/api/Assignments", new { userId = employeeId, deviceId = await Phase6Api.DeviceIdAsync(_factory, code) });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task DeviceWithReturnedHistory_CanBeDeleted_AndItsHistoryStays()
    {
        var client = await _factory.CreateClientAsync();
        var code = await Phase6Api.CreateDeviceAsync(client);
        var employeeId = await Phase6Api.CreateEmployeeAsync(client);
        var assignmentId = await Phase6Api.AssignAsync(client, _factory, code, employeeId);
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsync($"/api/Assignments/{assignmentId}/return", null)).StatusCode);

        var response = await client.DeleteAsync($"/api/Devices/by-code/{code}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var history = await client.GetFromJsonAsync<List<Dictionary<string, JsonElement>>>("/api/Assignments");
        var row = Assert.Single(history!, x => x["dbId"].GetInt32() == assignmentId);
        Assert.True(row["deviceDeleted"].GetBoolean());
        await using var db = _factory.CreateDbContext();
        Assert.True(await db.Assignments.AnyAsync(x => x.Id == assignmentId));
    }

    [Fact]
    public async Task AssignedDevice_IsRefused_NamingTheEmployee()
    {
        var client = await _factory.CreateClientAsync();
        var code = await Phase6Api.CreateDeviceAsync(client);
        var employeeId = await Phase6Api.CreateEmployeeAsync(client, "Ahmed Ali");
        await Phase6Api.AssignAsync(client, _factory, code, employeeId);

        var response = await client.DeleteAsync($"/api/Devices/by-code/{code}");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("This device is assigned to Ahmed Ali. Return it from Ahmed Ali first.", await TestApi.MessageAsync(response));
        Assert.True(await Phase6Api.ListedAsync(client, code));
    }

    [Fact]
    public async Task Delete_IsAudited_WithTheActor()
    {
        var client = await _factory.CreateClientAsync();
        var code = await Phase6Api.CreateDeviceAsync(client);

        await client.DeleteAsync($"/api/Devices/by-code/{code}");

        await using var db = _factory.CreateDbContext();
        var entry = await db.AuditLogs.SingleAsync(x => x.LogAction == "Delete" && x.Target.EndsWith($"({code})"));
        Assert.Equal(Phase6Api.SuperAdminDisplayName, entry.Actor);
    }

    [Fact]
    public async Task SupportIT_CantDeleteOrBulkDelete()
    {
        var superAdmin = await _factory.CreateClientAsync();
        var support = await TestApi.ClientWithRoleAsync(_factory, "SupportIT");
        var code = await Phase6Api.CreateDeviceAsync(superAdmin);

        Assert.Equal(HttpStatusCode.Forbidden, (await support.DeleteAsync($"/api/Devices/by-code/{code}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Phase6Api.BulkDeleteAsync(support, code)).StatusCode);
        Assert.True(await Phase6Api.ListedAsync(superAdmin, code));
    }

    [Fact]
    public async Task NewDeviceCode_SkipsTheCodesOfDeletedDevices()
    {
        var client = await _factory.CreateClientAsync();
        var code = await Phase6Api.CreateDeviceAsync(client);
        await client.DeleteAsync($"/api/Devices/by-code/{code}");

        var next = await Phase6Api.CreateDeviceAsync(client);

        Assert.True(int.Parse(next[4..]) > int.Parse(code[4..]), $"{next} should come after the deleted {code}");
    }
}

[Collection(ApiCollection.Name)]
public class BulkDeleteTests
{
    private readonly ApiFactory _factory;

    public BulkDeleteTests(ApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task MixedSelection_DeletesWhatItCan_AndExplainsTheRest()
    {
        var client = await _factory.CreateClientAsync();
        var first = await Phase6Api.CreateDeviceAsync(client);
        var second = await Phase6Api.CreateDeviceAsync(client);
        var assigned = await Phase6Api.CreateDeviceAsync(client);
        var alreadyDeleted = await Phase6Api.CreateDeviceAsync(client);
        var employeeId = await Phase6Api.CreateEmployeeAsync(client, "Ahmed Hassan");
        await Phase6Api.AssignAsync(client, _factory, assigned, employeeId);
        await client.DeleteAsync($"/api/Devices/by-code/{alreadyDeleted}");

        var response = await Phase6Api.BulkDeleteAsync(client, first, assigned, "DEV-NOPE", alreadyDeleted, second, first.ToLowerInvariant(), " ");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(2, body.GetProperty("deleted").GetInt32());
        Assert.Equal(3, body.GetProperty("skipped").GetInt32());

        var results = body.GetProperty("results").EnumerateArray()
            .Select(x => (Code: x.GetProperty("code").GetString(), Outcome: x.GetProperty("outcome").GetString(), Reason: x.GetProperty("reason").GetString()))
            .ToList();
        Assert.Equal(new (string?, string?, string?)[]
        {
            (first, "deleted", null),
            (assigned, "skipped", $"{assigned} is assigned to Ahmed Hassan. Return it from Ahmed Hassan first."),
            ("DEV-NOPE", "skipped", "Device not found"),
            (alreadyDeleted, "skipped", "Already deleted"),
            (second, "deleted", null)
        }, results.ToArray());

        Assert.False(await Phase6Api.ListedAsync(client, first));
        Assert.False(await Phase6Api.ListedAsync(client, second));
        Assert.True(await Phase6Api.ListedAsync(client, assigned));
    }

    [Fact]
    public async Task EachDeletedDevice_GetsItsOwnAuditEntry()
    {
        var client = await _factory.CreateClientAsync();
        var codes = new[] { await Phase6Api.CreateDeviceAsync(client), await Phase6Api.CreateDeviceAsync(client), await Phase6Api.CreateDeviceAsync(client) };

        await Phase6Api.BulkDeleteAsync(client, codes);

        await using var db = _factory.CreateDbContext();
        foreach (var code in codes)
            Assert.Equal(1, await db.AuditLogs.CountAsync(x => x.LogAction == "Delete" && x.Target.EndsWith($"({code})")));
    }

    [Fact]
    public async Task EmptySelection_Returns400()
    {
        var client = await _factory.CreateClientAsync();

        var response = await Phase6Api.BulkDeleteAsync(client);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Select at least one device", await TestApi.MessageAsync(response));
    }

    [Fact]
    public async Task Admin_CanBulkDelete()
    {
        var admin = await TestApi.ClientWithRoleAsync(_factory, "Admin");
        var code = await Phase6Api.CreateDeviceAsync(admin);

        var body = await (await Phase6Api.BulkDeleteAsync(admin, code)).Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(1, body.GetProperty("deleted").GetInt32());
    }
}

[Collection(ApiCollection.Name)]
public class RestoreAndShowDeletedTests
{
    private readonly ApiFactory _factory;

    public RestoreAndShowDeletedTests(ApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task SuperAdmin_SeesDeletedDevices_WithIncludeDeleted()
    {
        var client = await _factory.CreateClientAsync();
        var code = await Phase6Api.CreateDeviceAsync(client);
        await client.DeleteAsync($"/api/Devices/by-code/{code}");

        var list = await Phase6Api.ListAsync(client, "/api/Devices?includeDeleted=true");

        var row = Assert.Single(list, x => x["code"].GetString() == code);
        Assert.True(row["isDeleted"].GetBoolean());
        Assert.Equal(Phase6Api.SuperAdminDisplayName, row["deletedBy"].GetString());
        Assert.NotEqual(JsonValueKind.Null, row["deletedAt"].ValueKind);
    }

    [Fact]
    public async Task OthersCantListDeletedDevices()
    {
        var admin = await TestApi.ClientWithRoleAsync(_factory, "Admin");

        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync("/api/Devices?includeDeleted=true")).StatusCode);
    }

    [Fact]
    public async Task Restore_BringsTheDeviceBack_AndIsAudited()
    {
        var client = await _factory.CreateClientAsync();
        var code = await Phase6Api.CreateDeviceAsync(client);
        await client.DeleteAsync($"/api/Devices/by-code/{code}");

        var response = await client.PutAsync($"/api/Devices/by-code/{code}/restore", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(await Phase6Api.ListedAsync(client, code));
        await using var db = _factory.CreateDbContext();
        var device = await db.Devices.SingleAsync(x => x.DeviceCode == code);
        Assert.False(device.IsDeleted);
        Assert.Null(device.DeletedAt);
        Assert.Null(device.DeletedBy);
        Assert.True(await db.AuditLogs.AnyAsync(x => x.LogAction == "Restore" && x.Target.EndsWith($"({code})")));
    }

    [Fact]
    public async Task Restore_IsSuperAdminOnly()
    {
        var superAdmin = await _factory.CreateClientAsync();
        var admin = await TestApi.ClientWithRoleAsync(_factory, "Admin");
        var code = await Phase6Api.CreateDeviceAsync(superAdmin);
        await superAdmin.DeleteAsync($"/api/Devices/by-code/{code}");

        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PutAsync($"/api/Devices/by-code/{code}/restore", null)).StatusCode);
        Assert.False(await Phase6Api.ListedAsync(superAdmin, code));
    }

    [Fact]
    public async Task Restore_OfADeviceThatIsNotDeleted_Returns400()
    {
        var client = await _factory.CreateClientAsync();
        var code = await Phase6Api.CreateDeviceAsync(client);

        var response = await client.PutAsync($"/api/Devices/by-code/{code}/restore", null);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("This device is not deleted", await TestApi.MessageAsync(response));
    }
}

[Collection(ApiCollection.Name)]
public class DeletedIdentifierConflictTests
{
    private const string RestoreHint = ", a deleted device. A SuperAdmin can restore it from Devices → Show deleted.";

    private readonly ApiFactory _factory;

    public DeletedIdentifierConflictTests(ApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task SerialOfADeletedDevice_Returns409_SayingItIsDeletedAndCanBeRestored()
    {
        var client = await _factory.CreateClientAsync();
        var serial = TestApi.Unique("SN-").ToUpperInvariant();
        var form = TestApi.DeviceForm("Laptop", serial: serial);
        var code = await Phase6Api.CreateDeviceAsync(client, form);
        var name = (await Phase4Api.GetDeviceAsync(client, code)).Text("name");
        await client.DeleteAsync($"/api/Devices/by-code/{code}");

        var response = await client.PostAsync("/api/Devices", TestApi.DeviceForm("Laptop", serial: serial.ToLowerInvariant()));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal($"Serial number {serial} already exists on device {code} ({name}){RestoreHint}", await TestApi.MessageAsync(response));
    }

    [Fact]
    public async Task CheckSerial_ReportsADeletedOwner()
    {
        var client = await _factory.CreateClientAsync();
        var serial = TestApi.Unique("SN-").ToUpperInvariant();
        var code = await Phase6Api.CreateDeviceAsync(client, TestApi.DeviceForm("Laptop", serial: serial));
        await client.DeleteAsync($"/api/Devices/by-code/{code}");

        var result = await client.GetFromJsonAsync<JsonElement>($"/api/Devices/check-serial?serial={serial}");

        Assert.True(result.GetProperty("exists").GetBoolean());
        Assert.True(result.GetProperty("isDeleted").GetBoolean());
        Assert.Equal(code, result.GetProperty("deviceCode").GetString());
    }

    [Fact]
    public async Task ImeiOfADeletedDevice_Returns409_SayingItIsDeleted()
    {
        var client = await _factory.CreateClientAsync();
        var imei = Phase4Api.NewImei();
        var code = await Phase6Api.CreateDeviceAsync(client, Phase4Api.MobileForm(imei));
        await client.DeleteAsync($"/api/Devices/by-code/{code}");

        var response = await client.PostAsync("/api/Devices", Phase4Api.MobileForm(imei));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal($"IMEI {imei} already exists on {code}{RestoreHint}", await TestApi.MessageAsync(response));
    }

    [Fact]
    public async Task PhoneNumberOfADeletedSimLine_Returns409_SayingItIsDeleted()
    {
        var client = await _factory.CreateClientAsync();
        var phone = Phase4Api.NewPhoneNumber();
        var code = await Phase6Api.CreateDeviceAsync(client, Phase4Api.SimForm(phoneNumber: phone));
        await client.DeleteAsync($"/api/Devices/by-code/{code}");

        var response = await client.PostAsync("/api/Devices", Phase4Api.SimForm(phoneNumber: phone));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal($"Phone number {phone} already exists on {code}{RestoreHint}", await TestApi.MessageAsync(response));
    }

    [Fact]
    public async Task SerialOfALiveDevice_KeepsTheOldMessage()
    {
        var client = await _factory.CreateClientAsync();
        var serial = TestApi.Unique("SN-").ToUpperInvariant();
        var code = await Phase6Api.CreateDeviceAsync(client, TestApi.DeviceForm("Laptop", serial: serial));

        var response = await client.PostAsync("/api/Devices", TestApi.DeviceForm("Laptop", serial: serial));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var message = await TestApi.MessageAsync(response);
        Assert.DoesNotContain("deleted", message);
        Assert.StartsWith($"Serial number {serial} already exists on device {code} (", message);
    }

    [Fact]
    public async Task PlanUsedOnlyByADeletedSimLine_CantBeDeleted()
    {
        var client = await _factory.CreateClientAsync();
        var planId = await Phase5Api.CreatePlanAsync(client, "Vodafone");
        var code = await Phase6Api.CreateDeviceAsync(client, Phase5Api.SimWithPlan("Vodafone", planId));
        await client.DeleteAsync($"/api/Devices/by-code/{code}");

        var response = await client.DeleteAsync($"/api/SimPlans/{planId}");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("This plan is used by 1 SIM lines (1 of them deleted). Deactivate it instead.", await TestApi.MessageAsync(response));
    }
}
