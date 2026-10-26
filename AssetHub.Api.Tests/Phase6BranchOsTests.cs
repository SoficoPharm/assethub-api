using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace AssetHub.Api.Tests;

[Collection(ApiCollection.Name)]
public class BranchesTests
{
    private readonly ApiFactory _factory;

    public BranchesTests(ApiFactory factory)
    {
        _factory = factory;
    }

    private static string NewCode() => "C" + Guid.NewGuid().ToString("N")[..7].ToUpperInvariant();

    [Fact]
    public async Task Create_TrimsAndUpperCasesTheCode_ActiveByDefault()
    {
        var client = await _factory.CreateClientAsync();
        var code = NewCode();
        var name = TestApi.Unique("Giza ");

        var response = await client.PostAsJsonAsync("/api/Branches", new { name = $" {name} ", code = $" {code.ToLowerInvariant()} ", address = "  " });

        var branch = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(name, branch.GetProperty("name").GetString());
        Assert.Equal(code, branch.GetProperty("code").GetString());
        Assert.Equal(JsonValueKind.Null, branch.GetProperty("address").ValueKind);
        Assert.True(branch.GetProperty("isActive").GetBoolean());
        Assert.Equal(0, branch.GetProperty("devicesCount").GetInt32());
        Assert.Equal(0, branch.GetProperty("employeesCount").GetInt32());
    }

    [Theory]
    [InlineData("", "HQ", "Branch name is required")]
    [InlineData("X", "", "Branch code is required")]
    [InlineData("X", "ABCDEFGHIJK", "Branch code can be at most 10 characters")]
    [InlineData("X", "HQ-1", "Branch code can only contain letters and digits, e.g. HQ or GIZA")]
    public async Task InvalidBranch_Returns400(string name, string code, string message)
    {
        var client = await _factory.CreateClientAsync();

        var response = await client.PostAsJsonAsync("/api/Branches", new { name, code });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(message, await TestApi.MessageAsync(response));
    }

    [Fact]
    public async Task NameAndCode_AreUnique()
    {
        var client = await _factory.CreateClientAsync();
        var code = NewCode();
        var name = TestApi.Unique("Nasr City ");
        await Phase6Api.CreateBranchAsync(client, code, name: name);

        var sameName = await client.PostAsJsonAsync("/api/Branches", new { name = name.ToUpperInvariant(), code = NewCode() });
        var sameCode = await client.PostAsJsonAsync("/api/Branches", new { name = TestApi.Unique("Other "), code = code.ToLowerInvariant() });

        Assert.Equal(HttpStatusCode.Conflict, sameName.StatusCode);
        Assert.Equal($"Branch {name.ToUpperInvariant()} already exists", await TestApi.MessageAsync(sameName));
        Assert.Equal(HttpStatusCode.Conflict, sameCode.StatusCode);
        Assert.Equal($"Branch code {code} already exists", await TestApi.MessageAsync(sameCode));
    }

    [Fact]
    public async Task Update_ChangesTheBranch_AndNullIsActiveKeepsIt()
    {
        var client = await _factory.CreateClientAsync();
        var id = await Phase6Api.CreateBranchAsync(client, isActive: false);
        var code = NewCode();

        var response = await client.PutAsJsonAsync($"/api/Branches/{id}", new { name = "Renamed " + code, code, address = "12 Tahrir St", isActive = (bool?)null });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var branch = await client.GetFromJsonAsync<JsonElement>($"/api/Branches/{id}");
        Assert.Equal(code, branch.GetProperty("code").GetString());
        Assert.Equal("12 Tahrir St", branch.GetProperty("address").GetString());
        Assert.False(branch.GetProperty("isActive").GetBoolean());
    }

    [Fact]
    public async Task Delete_UnusedBranch_Succeeds_AndCrudIsAudited()
    {
        var client = await _factory.CreateClientAsync();
        var code = NewCode();
        var name = TestApi.Unique("Temp ");
        var id = await Phase6Api.CreateBranchAsync(client, code, name: name);
        await client.PutAsJsonAsync($"/api/Branches/{id}", new { name, code, isActive = false });

        var response = await client.DeleteAsync($"/api/Branches/{id}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await using var db = _factory.CreateDbContext();
        Assert.False(await db.Branches.AnyAsync(x => x.Id == id));
        var actions = await db.AuditLogs.Where(x => x.Target == $"{name} ({code})").OrderBy(x => x.Id).Select(x => x.LogAction).ToListAsync();
        Assert.Equal(new[] { "Create", "Update", "Delete" }, actions);
    }

    [Fact]
    public async Task Delete_BranchUsedByDevicesAndEmployees_Returns409()
    {
        var client = await _factory.CreateClientAsync();
        var id = await Phase6Api.CreateBranchAsync(client);
        await Phase6Api.CreateDeviceAsync(client, Phase6Api.WithBranch(TestApi.DeviceForm("Bag"), id));
        await Phase6Api.CreateDeviceAsync(client, Phase6Api.WithBranch(TestApi.DeviceForm("Bag"), id));
        await Phase6Api.CreateEmployeeAsync(client, branchId: id);

        var response = await client.DeleteAsync($"/api/Branches/{id}");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("This branch is used by 2 devices and 1 employee. Deactivate it instead.", await TestApi.MessageAsync(response));
        var branch = await client.GetFromJsonAsync<JsonElement>($"/api/Branches/{id}");
        Assert.Equal(2, branch.GetProperty("devicesCount").GetInt32());
        Assert.Equal(1, branch.GetProperty("employeesCount").GetInt32());
    }

    [Fact]
    public async Task Delete_BranchUsedOnlyByADeletedDevice_Returns409()
    {
        var client = await _factory.CreateClientAsync();
        var id = await Phase6Api.CreateBranchAsync(client);
        var code = await Phase6Api.CreateDeviceAsync(client, Phase6Api.WithBranch(TestApi.DeviceForm("Bag"), id));
        await client.DeleteAsync($"/api/Devices/by-code/{code}");

        var response = await client.DeleteAsync($"/api/Branches/{id}");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("This branch is used by 1 device. Deactivate it instead.", await TestApi.MessageAsync(response));
    }

    [Fact]
    public async Task Roles_AnyoneReads_SupportITEdits_OnlyDeleteRolesDelete()
    {
        var viewer = await TestApi.ClientWithRoleAsync(_factory, "Viewer");
        var support = await TestApi.ClientWithRoleAsync(_factory, "SupportIT");

        Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync("/api/Branches")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsJsonAsync("/api/Branches", new { name = TestApi.Unique("V "), code = NewCode() })).StatusCode);

        var id = await Phase6Api.CreateBranchAsync(support);
        Assert.Equal(HttpStatusCode.Forbidden, (await support.DeleteAsync($"/api/Branches/{id}")).StatusCode);
    }

    [Fact]
    public async Task DeviceAndEmployee_GetTheBranch_InListsAndByCode()
    {
        var client = await _factory.CreateClientAsync();
        var code = NewCode();
        var id = await Phase6Api.CreateBranchAsync(client, code);
        var deviceCode = await Phase6Api.CreateDeviceAsync(client, Phase6Api.WithBranch(TestApi.DeviceForm("Bag"), id));
        var employeeId = await Phase6Api.CreateEmployeeAsync(client, branchId: id);

        var device = await Phase4Api.GetDeviceAsync(client, deviceCode);
        var employees = await client.GetFromJsonAsync<List<Dictionary<string, JsonElement>>>("/api/Users");
        var employee = employees!.Single(x => x["id"].GetInt32() == employeeId);

        Assert.Equal(id, device["branchId"].GetInt32());
        Assert.Equal(code, device.Text("branchCode"));
        Assert.Equal(id, employee["branchId"].GetInt32());
        Assert.Equal(code, employee["branchCode"].GetString());
    }

    [Fact]
    public async Task InactiveBranch_CantBeChosen_ButARecordKeepsItsOwn()
    {
        var client = await _factory.CreateClientAsync();
        var id = await Phase6Api.CreateBranchAsync(client);
        var deviceCode = await Phase6Api.CreateDeviceAsync(client, Phase6Api.WithBranch(TestApi.DeviceForm("Bag"), id));
        var branch = await client.GetFromJsonAsync<JsonElement>($"/api/Branches/{id}");
        await client.PutAsJsonAsync($"/api/Branches/{id}", new { name = branch.GetProperty("name").GetString(), code = branch.GetProperty("code").GetString(), isActive = false });

        var newDevice = await client.PostAsync("/api/Devices", Phase6Api.WithBranch(TestApi.DeviceForm("Bag"), id));
        var keep = await client.PutAsync($"/api/Devices/by-code/{deviceCode}", Phase6Api.WithBranch(TestApi.DeviceForm("Bag"), id));
        var employeeForm = TestApi.EmployeeForm("Inactive Branch", "");
        employeeForm.Add(new StringContent(id.ToString()), "BranchId");
        var newEmployee = await client.PostAsync("/api/Users", employeeForm);

        Assert.Equal(HttpStatusCode.BadRequest, newDevice.StatusCode);
        Assert.Equal($"Branch {branch.GetProperty("name").GetString()} is inactive and can't be chosen", await TestApi.MessageAsync(newDevice));
        Assert.Equal(HttpStatusCode.OK, keep.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, newEmployee.StatusCode);
    }

    [Fact]
    public async Task UnknownBranch_Returns400()
    {
        var client = await _factory.CreateClientAsync();

        var response = await client.PostAsync("/api/Devices", Phase6Api.WithBranch(TestApi.DeviceForm("Bag"), 999_999));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Branch not found", await TestApi.MessageAsync(response));
    }

    [Fact]
    public async Task Assign_GivesADeviceWithoutABranch_TheEmployeesBranch()
    {
        var client = await _factory.CreateClientAsync();
        var employeeBranch = await Phase6Api.CreateBranchAsync(client);
        var otherBranch = await Phase6Api.CreateBranchAsync(client);
        var noBranch = await Phase6Api.CreateDeviceAsync(client);
        var hasBranch = await Phase6Api.CreateDeviceAsync(client, Phase6Api.WithBranch(TestApi.DeviceForm("Bag"), otherBranch));
        var employeeId = await Phase6Api.CreateEmployeeAsync(client, branchId: employeeBranch);

        await Phase6Api.AssignAsync(client, _factory, noBranch, employeeId);
        await Phase6Api.AssignAsync(client, _factory, hasBranch, employeeId);

        Assert.Equal(employeeBranch, (await Phase4Api.GetDeviceAsync(client, noBranch))["branchId"].GetInt32());
        Assert.Equal(otherBranch, (await Phase4Api.GetDeviceAsync(client, hasBranch))["branchId"].GetInt32());
    }

    [Fact]
    public async Task DashboardAndReports_FilterByBranch()
    {
        var client = await _factory.CreateClientAsync();
        var id = await Phase6Api.CreateBranchAsync(client);
        await Phase6Api.CreateDeviceAsync(client, Phase6Api.WithBranch(TestApi.DeviceForm("Bag"), id));
        await Phase6Api.CreateDeviceAsync(client, Phase6Api.WithBranch(TestApi.DeviceForm("Printer"), id));
        await Phase6Api.CreateDeviceAsync(client);
        await Phase6Api.CreateEmployeeAsync(client, branchId: id);

        var dashboard = await client.GetFromJsonAsync<JsonElement>($"/api/Dashboard?branchId={id}");
        var reports = await client.GetFromJsonAsync<JsonElement>($"/api/Reports?range=All&branchId={id}");

        var cards = dashboard.GetProperty("statCards").EnumerateArray().ToDictionary(x => x.GetProperty("label").GetString()!, x => x.GetProperty("value").GetString());
        Assert.Equal("2", cards["Total Devices"]);
        Assert.Equal("1", cards["Total Employees"]);
        Assert.Equal(2, reports.GetProperty("availabilityStatus").GetProperty("totalDevices").GetInt32());
        Assert.Equal(2, reports.GetProperty("devicesPerType").GetArrayLength());
    }
}

[Collection(ApiCollection.Name)]
public class OsInfoTests
{
    private readonly ApiFactory _factory;

    public OsInfoTests(ApiFactory factory)
    {
        _factory = factory;
    }

    /// <summary>A Laptop (or the given type) form with the fields the JSON import sends.</summary>
    private static MultipartFormDataContent OsForm(string osName = "Microsoft Windows 10 Pro", string type = "Laptop", string tpm = "2.0",
        string secureBoot = "true", string win11Ready = "true", string scanDate = "2026-10-26T12:30:00+03:00", int? branchId = null)
    {
        var form = TestApi.DeviceForm(type);
        form.Add(new StringContent(osName), "OsName");
        form.Add(new StringContent("10.0.19045"), "OsVersion");
        form.Add(new StringContent("19045.5011"), "OsBuild");
        form.Add(new StringContent(tpm), "TpmVersion");
        form.Add(new StringContent(secureBoot), "SecureBoot");
        form.Add(new StringContent(win11Ready), "Win11Ready");
        form.Add(new StringContent(scanDate), "LastScanAt");
        return Phase6Api.WithBranch(form, branchId);
    }

    [Fact]
    public async Task Laptop_StoresTheImportedOsFields_WithTheScanDateInUtc()
    {
        var client = await _factory.CreateClientAsync();

        var code = await Phase6Api.CreateDeviceAsync(client, OsForm());

        var device = await Phase4Api.GetDeviceAsync(client, code);
        Assert.Equal("Microsoft Windows 10 Pro", device.Text("osName"));
        Assert.Equal("10.0.19045", device.Text("osVersion"));
        Assert.Equal("19045.5011", device.Text("osBuild"));
        Assert.Equal("2.0", device.Text("tpmVersion"));
        Assert.True(device["secureBoot"].GetBoolean());
        Assert.True(device["win11Ready"].GetBoolean());
        Assert.Equal(new DateTime(2026, 10, 26, 9, 30, 0, DateTimeKind.Utc), device["lastScanAt"].GetDateTime().ToUniversalTime());
    }

    [Fact]
    public async Task UnknownValues_AreStoredAsNull()
    {
        var client = await _factory.CreateClientAsync();

        var code = await Phase6Api.CreateDeviceAsync(client, OsForm(tpm: "Unknown", secureBoot: "", win11Ready: "", scanDate: ""));

        var device = await Phase4Api.GetDeviceAsync(client, code);
        Assert.Null(device.Text("tpmVersion"));
        Assert.Equal(JsonValueKind.Null, device["secureBoot"].ValueKind);
        Assert.Equal(JsonValueKind.Null, device["win11Ready"].ValueKind);
        Assert.Equal(JsonValueKind.Null, device["lastScanAt"].ValueKind);
    }

    [Fact]
    public async Task OtherTypes_DontKeepOsFields()
    {
        var client = await _factory.CreateClientAsync();

        var code = await Phase6Api.CreateDeviceAsync(client, OsForm(type: "Printer"));

        var device = await Phase4Api.GetDeviceAsync(client, code);
        Assert.Null(device.Text("osName"));
        Assert.Equal(JsonValueKind.Null, device["win11Ready"].ValueKind);
        Assert.Equal(JsonValueKind.Null, device["lastScanAt"].ValueKind);
    }

    [Fact]
    public async Task Edit_KeepsOrReplacesTheOsFields()
    {
        var client = await _factory.CreateClientAsync();
        var code = await Phase6Api.CreateDeviceAsync(client, OsForm());

        var response = await client.PutAsync($"/api/Devices/by-code/{code}", OsForm("Microsoft Windows 11 Pro", win11Ready: "false"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var device = await Phase4Api.GetDeviceAsync(client, code);
        Assert.Equal("Microsoft Windows 11 Pro", device.Text("osName"));
        Assert.False(device["win11Ready"].GetBoolean());
    }

    [Fact]
    public async Task InvalidScanDate_OrTooLongOsName_Returns400()
    {
        var client = await _factory.CreateClientAsync();

        var badDate = await client.PostAsync("/api/Devices", OsForm(scanDate: "yesterday"));
        var longName = await client.PostAsync("/api/Devices", OsForm(new string('W', 201)));

        Assert.Equal("Last scan date must be a date and time, e.g. 2026-10-26T09:30:00Z", await TestApi.MessageAsync(badDate));
        Assert.Equal("OS name can be at most 200 characters", await TestApi.MessageAsync(longName));
    }

    [Fact]
    public async Task Reports_CountWindows10And11PerBranch_WithUpgradeReadyWindows10()
    {
        var client = await _factory.CreateClientAsync();
        var id = await Phase6Api.CreateBranchAsync(client);
        await Phase6Api.CreateDeviceAsync(client, OsForm("Microsoft Windows 10 Pro", win11Ready: "true", branchId: id));
        await Phase6Api.CreateDeviceAsync(client, OsForm("Microsoft Windows 10 Enterprise", win11Ready: "false", branchId: id));
        await Phase6Api.CreateDeviceAsync(client, OsForm("Microsoft Windows 10 Pro", win11Ready: "", branchId: id));
        await Phase6Api.CreateDeviceAsync(client, OsForm("Microsoft Windows 11 Pro", branchId: id));
        await Phase6Api.CreateDeviceAsync(client, OsForm("Ubuntu 24.04", branchId: id));
        var deleted = await Phase6Api.CreateDeviceAsync(client, OsForm("Microsoft Windows 11 Pro", branchId: id));
        await client.DeleteAsync($"/api/Devices/by-code/{deleted}");

        var reports = await client.GetFromJsonAsync<JsonElement>($"/api/Reports?range=This Year&branchId={id}");

        var row = Assert.Single(reports.GetProperty("windowsPerBranch").EnumerateArray());
        Assert.Equal(id, row.GetProperty("branchId").GetInt32());
        Assert.Equal(3, row.GetProperty("windows10").GetInt32());
        Assert.Equal(1, row.GetProperty("windows10Ready").GetInt32());
        Assert.Equal(1, row.GetProperty("windows11").GetInt32());
        Assert.Equal(3, reports.GetProperty("windowsTotals").GetProperty("windows10").GetInt32());
    }
}
