using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace AssetHub.Api.Tests;

internal static class Phase5Api
{
    public static object Plan(string name, string carrier = "Vodafone", string planType = "Voice", string? details = null, bool? isActive = null) =>
        new { name, carrier, planType, details, isActive };

    /// <summary>Creates a plan (as the given client) and returns its id.</summary>
    public static async Task<int> CreatePlanAsync(HttpClient client, string carrier = "Vodafone", bool isActive = true, string? name = null)
    {
        var response = await client.PostAsJsonAsync("/api/SimPlans", Plan(name ?? TestApi.Unique("Plan "), carrier, isActive: isActive));
        return await TestApi.ReadAsync<int>(response, "id");
    }

    public static async Task<Dictionary<string, JsonElement>> GetPlanAsync(HttpClient client, int id) =>
        (await client.GetFromJsonAsync<Dictionary<string, JsonElement>>($"/api/SimPlans/{id}"))!;

    /// <summary>A SIM Line form with a plan (and optional SIM serial).</summary>
    public static MultipartFormDataContent SimWithPlan(string carrier, int? planId, string? phoneNumber = null, string serial = "") =>
        Phase4Api.SimForm(carrier, phoneNumber, extra: new[] { ("SimPlanId", planId?.ToString() ?? ""), ("SerialNumber", serial) });
}

[Collection(ApiCollection.Name)]
public class SimPlansTests
{
    private readonly ApiFactory _factory;

    public SimPlansTests(ApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Create_ReturnsThePlan_ActiveByDefault_WithCanonicalValues()
    {
        var client = await _factory.CreateClientAsync();
        var name = TestApi.Unique("Flex ");

        var response = await client.PostAsJsonAsync("/api/SimPlans", Phase5Api.Plan($"  {name} ", "vodafone", "voice & data", "  "));

        var plan = (await response.Content.ReadFromJsonAsync<Dictionary<string, JsonElement>>())!;
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(name, plan["name"].GetString());
        Assert.Equal("Vodafone", plan["carrier"].GetString());
        Assert.Equal("Voice & Data", plan["planType"].GetString());
        Assert.Equal(JsonValueKind.Null, plan["details"].ValueKind);
        Assert.True(plan["isActive"].GetBoolean());
        Assert.Equal(0, plan["simLinesCount"].GetInt32());
    }

    [Fact]
    public async Task Create_Inactive_IsStoredInactive()
    {
        var client = await _factory.CreateClientAsync();

        var id = await Phase5Api.CreatePlanAsync(client, isActive: false);

        Assert.False((await Phase5Api.GetPlanAsync(client, id))["isActive"].GetBoolean());
    }

    [Theory]
    [InlineData("", "Vodafone", "Voice", null, "Plan name is required")]
    [InlineData("   ", "Vodafone", "Voice", null, "Plan name is required")]
    [InlineData("X", "", "Voice", null, "Carrier is required")]
    [InlineData("X", "Telecom", "Voice", null, "Carrier must be one of: Vodafone, Orange, Etisalat, WE")]
    [InlineData("X", "WE", "", null, "Plan type is required")]
    [InlineData("X", "WE", "SMS", null, "Plan type must be one of: Voice, Data, Voice & Data")]
    public async Task InvalidPlan_Returns400(string name, string carrier, string planType, string? details, string message)
    {
        var client = await _factory.CreateClientAsync();

        var response = await client.PostAsJsonAsync("/api/SimPlans", Phase5Api.Plan(name, carrier, planType, details));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(message, await TestApi.MessageAsync(response));
    }

    [Fact]
    public async Task TooLongNameOrDetails_Returns400()
    {
        var client = await _factory.CreateClientAsync();

        var longName = await client.PostAsJsonAsync("/api/SimPlans", Phase5Api.Plan(new string('n', 101)));
        var longDetails = await client.PostAsJsonAsync("/api/SimPlans", Phase5Api.Plan(TestApi.Unique("P "), details: new string('d', 1001)));
        var maxSizes = await client.PostAsJsonAsync("/api/SimPlans", Phase5Api.Plan(TestApi.Unique("P ").PadRight(100, 'x'), details: new string('d', 1000)));

        Assert.Equal("Plan name can be at most 100 characters", await TestApi.MessageAsync(longName));
        Assert.Equal("Details can be at most 1000 characters", await TestApi.MessageAsync(longDetails));
        Assert.Equal(HttpStatusCode.OK, maxSizes.StatusCode);
    }

    [Fact]
    public async Task Name_IsUniquePerCarrier_IgnoringCase()
    {
        var client = await _factory.CreateClientAsync();
        var name = TestApi.Unique("Red ");
        await Phase5Api.CreatePlanAsync(client, "Vodafone", name: name);

        var sameCarrier = await client.PostAsJsonAsync("/api/SimPlans", Phase5Api.Plan($" {name.ToUpperInvariant()} ", "Vodafone"));
        var otherCarrier = await client.PostAsJsonAsync("/api/SimPlans", Phase5Api.Plan(name, "Orange"));

        Assert.Equal(HttpStatusCode.Conflict, sameCarrier.StatusCode);
        Assert.Equal($"Plan {name.ToUpperInvariant()} already exists for Vodafone", await TestApi.MessageAsync(sameCarrier));
        Assert.Equal(HttpStatusCode.OK, otherCarrier.StatusCode);
    }

    [Fact]
    public async Task Update_ToAnotherPlansName_Returns409_ButKeepingItsOwnNameSucceeds()
    {
        var client = await _factory.CreateClientAsync();
        var taken = TestApi.Unique("Taken ");
        await Phase5Api.CreatePlanAsync(client, "Etisalat", name: taken);
        var own = TestApi.Unique("Own ");
        var id = await Phase5Api.CreatePlanAsync(client, "Etisalat", name: own);

        var conflict = await client.PutAsJsonAsync($"/api/SimPlans/{id}", Phase5Api.Plan(taken.ToLowerInvariant(), "Etisalat"));
        var keep = await client.PutAsJsonAsync($"/api/SimPlans/{id}", Phase5Api.Plan(own.ToLowerInvariant(), "Etisalat", "Data", "50 GB"));

        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.Equal($"Plan {taken.ToLowerInvariant()} already exists for Etisalat", await TestApi.MessageAsync(conflict));
        Assert.Equal(HttpStatusCode.OK, keep.StatusCode);
        var plan = await Phase5Api.GetPlanAsync(client, id);
        Assert.Equal("Data", plan["planType"].GetString());
        Assert.Equal("50 GB", plan["details"].GetString());
    }

    [Fact]
    public async Task Update_CanDeactivateAndReactivate_AndKeepsTheStateWhenNotSent()
    {
        var client = await _factory.CreateClientAsync();
        var name = TestApi.Unique("Toggle ");
        var id = await Phase5Api.CreatePlanAsync(client, "WE", name: name);

        await client.PutAsJsonAsync($"/api/SimPlans/{id}", Phase5Api.Plan(name, "WE", isActive: false));
        Assert.False((await Phase5Api.GetPlanAsync(client, id))["isActive"].GetBoolean());

        await client.PutAsJsonAsync($"/api/SimPlans/{id}", Phase5Api.Plan(name, "WE"));
        Assert.False((await Phase5Api.GetPlanAsync(client, id))["isActive"].GetBoolean());

        await client.PutAsJsonAsync($"/api/SimPlans/{id}", Phase5Api.Plan(name, "WE", isActive: true));
        Assert.True((await Phase5Api.GetPlanAsync(client, id))["isActive"].GetBoolean());
    }

    [Fact]
    public async Task Get_FiltersByCarrier_AndReturns404ForAnUnknownId()
    {
        var client = await _factory.CreateClientAsync();
        var orangeId = await Phase5Api.CreatePlanAsync(client, "Orange");
        var weId = await Phase5Api.CreatePlanAsync(client, "WE");

        var orange = await client.GetFromJsonAsync<List<Dictionary<string, JsonElement>>>("/api/SimPlans?carrier=Orange");
        var all = await client.GetFromJsonAsync<List<Dictionary<string, JsonElement>>>("/api/SimPlans");

        Assert.All(orange!, p => Assert.Equal("Orange", p["carrier"].GetString()));
        Assert.Contains(orange!, p => p["id"].GetInt32() == orangeId);
        Assert.Contains(all!, p => p["id"].GetInt32() == weId);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/SimPlans/999999")).StatusCode);
    }

    [Fact]
    public async Task Delete_UnusedPlan_Succeeds()
    {
        var client = await _factory.CreateClientAsync();
        var id = await Phase5Api.CreatePlanAsync(client);

        Assert.Equal(HttpStatusCode.OK, (await client.DeleteAsync($"/api/SimPlans/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/SimPlans/{id}")).StatusCode);
    }

    [Fact]
    public async Task Delete_PlanUsedBySimLines_Returns409_AndKeepsIt()
    {
        var client = await _factory.CreateClientAsync();
        var id = await Phase5Api.CreatePlanAsync(client, "Orange");
        await TestApi.ReadAsync<string>(await client.PostAsync("/api/Devices", Phase5Api.SimWithPlan("Orange", id)), "deviceCode");
        await TestApi.ReadAsync<string>(await client.PostAsync("/api/Devices", Phase5Api.SimWithPlan("Orange", id)), "deviceCode");

        var response = await client.DeleteAsync($"/api/SimPlans/{id}");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("This plan is used by 2 SIM lines. Deactivate it instead.", await TestApi.MessageAsync(response));
        Assert.Equal(2, (await Phase5Api.GetPlanAsync(client, id))["simLinesCount"].GetInt32());
    }

    [Fact]
    public async Task ChangingTheCarrierOfAPlanInUse_Returns409()
    {
        var client = await _factory.CreateClientAsync();
        var name = TestApi.Unique("Moving ");
        var id = await Phase5Api.CreatePlanAsync(client, "Orange", name: name);
        await TestApi.ReadAsync<string>(await client.PostAsync("/api/Devices", Phase5Api.SimWithPlan("Orange", id)), "deviceCode");

        var response = await client.PutAsJsonAsync($"/api/SimPlans/{id}", Phase5Api.Plan(name, "WE"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("This plan is used by 1 SIM lines, so its carrier can't be changed.", await TestApi.MessageAsync(response));
    }

    [Fact]
    public async Task SupportIT_CanCreateAndEdit_ButNotDelete()
    {
        var support = await TestApi.ClientWithRoleAsync(_factory, "SupportIT");
        var name = TestApi.Unique("Support ");

        var id = await Phase5Api.CreatePlanAsync(support, "WE", name: name);
        var update = await support.PutAsJsonAsync($"/api/SimPlans/{id}", Phase5Api.Plan(name, "WE", "Data"));
        var delete = await support.DeleteAsync($"/api/SimPlans/{id}");

        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, delete.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await support.GetAsync($"/api/SimPlans/{id}")).StatusCode);
    }

    [Fact]
    public async Task Viewer_CanRead_ButNotCreate()
    {
        var viewer = await TestApi.ClientWithRoleAsync(_factory, "Viewer");

        Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync("/api/SimPlans")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsJsonAsync("/api/SimPlans", Phase5Api.Plan(TestApi.Unique("V ")))).StatusCode);
    }

    [Fact]
    public async Task CreateUpdateAndDelete_AreAudited()
    {
        var client = await _factory.CreateClientAsync();
        var name = TestApi.Unique("Audited ");
        var id = await Phase5Api.CreatePlanAsync(client, "Etisalat", name: name);
        await client.PutAsJsonAsync($"/api/SimPlans/{id}", Phase5Api.Plan(name, "Etisalat", isActive: false));
        await client.DeleteAsync($"/api/SimPlans/{id}");

        await using var db = _factory.CreateDbContext();
        var actions = await db.AuditLogs.Where(x => x.Target == $"{name} (Etisalat)").OrderBy(x => x.Id).Select(x => x.LogAction).ToListAsync();

        Assert.Equal(new[] { "Create", "Update", "Delete" }, actions);
    }
}

[Collection(ApiCollection.Name)]
public class SimLinePlanTests
{
    private readonly ApiFactory _factory;

    public SimLinePlanTests(ApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task SimLine_WithAPlanOfItsCarrier_ReturnsThePlanInListAndByCode()
    {
        var client = await _factory.CreateClientAsync();
        var name = TestApi.Unique("Gold ");
        var planId = await Phase5Api.CreatePlanAsync(client, "Vodafone", name: name);

        var code = await TestApi.ReadAsync<string>(await client.PostAsync("/api/Devices", Phase5Api.SimWithPlan("vodafone", planId)), "deviceCode");

        var device = await Phase4Api.GetDeviceAsync(client, code);
        Assert.Equal(planId, device["simPlanId"].GetInt32());
        Assert.Equal(name, device.Text("simPlanName"));
        var listed = (await client.GetFromJsonAsync<List<Dictionary<string, JsonElement>>>("/api/Devices"))!.Single(d => d["code"].GetString() == code);
        Assert.Equal(name, listed.Text("simPlanName"));
    }

    [Fact]
    public async Task PlanOfAnotherCarrier_Returns400_OnCreateAndUpdate()
    {
        var client = await _factory.CreateClientAsync();
        var name = TestApi.Unique("Orange plan ");
        var orangePlan = await Phase5Api.CreatePlanAsync(client, "Orange", name: name);
        var code = await TestApi.ReadAsync<string>(await client.PostAsync("/api/Devices", Phase5Api.SimWithPlan("Orange", orangePlan)), "deviceCode");

        var create = await client.PostAsync("/api/Devices", Phase5Api.SimWithPlan("Vodafone", orangePlan));
        var switchCarrier = await client.PutAsync($"/api/Devices/by-code/{code}", Phase5Api.SimWithPlan("WE", orangePlan));

        Assert.Equal(HttpStatusCode.BadRequest, create.StatusCode);
        Assert.Equal($"Plan {name} is not a Vodafone plan", await TestApi.MessageAsync(create));
        Assert.Equal($"Plan {name} is not a WE plan", await TestApi.MessageAsync(switchCarrier));
    }

    [Fact]
    public async Task InactivePlan_CantBeChosen_ButAnExistingSimKeepsIt()
    {
        var client = await _factory.CreateClientAsync();
        var name = TestApi.Unique("Old plan ");
        var planId = await Phase5Api.CreatePlanAsync(client, "Etisalat", name: name);
        var phone = Phase4Api.NewPhoneNumber();
        var code = await TestApi.ReadAsync<string>(await client.PostAsync("/api/Devices", Phase5Api.SimWithPlan("Etisalat", planId, phone)), "deviceCode");
        var otherCode = await TestApi.ReadAsync<string>(await client.PostAsync("/api/Devices", Phase5Api.SimWithPlan("Etisalat", null)), "deviceCode");
        await client.PutAsJsonAsync($"/api/SimPlans/{planId}", Phase5Api.Plan(name, "Etisalat", isActive: false));

        var newSim = await client.PostAsync("/api/Devices", Phase5Api.SimWithPlan("Etisalat", planId));
        var otherSim = await client.PutAsync($"/api/Devices/by-code/{otherCode}", Phase5Api.SimWithPlan("Etisalat", planId));
        var keep = await client.PutAsync($"/api/Devices/by-code/{code}", Phase5Api.SimWithPlan("Etisalat", planId, phone));

        Assert.Equal(HttpStatusCode.BadRequest, newSim.StatusCode);
        Assert.Equal($"Plan {name} is inactive and can't be chosen", await TestApi.MessageAsync(newSim));
        Assert.Equal(HttpStatusCode.BadRequest, otherSim.StatusCode);
        Assert.Equal(HttpStatusCode.OK, keep.StatusCode);
        Assert.Equal(planId, (await Phase4Api.GetDeviceAsync(client, code))["simPlanId"].GetInt32());
    }

    [Fact]
    public async Task UnknownPlan_Returns400()
    {
        var client = await _factory.CreateClientAsync();

        var response = await client.PostAsync("/api/Devices", Phase5Api.SimWithPlan("WE", 999999));

        Assert.Equal("SIM plan not found", await TestApi.MessageAsync(response));
    }

    [Fact]
    public async Task Plan_IsIgnoredForOtherTypes_AndClearedWhenASimLineChangesType()
    {
        var client = await _factory.CreateClientAsync();
        var planId = await Phase5Api.CreatePlanAsync(client, "WE");

        var bag = TestApi.DeviceForm("Bag", serial: "");
        bag.Add(new StringContent(planId.ToString()), "SimPlanId");
        var bagCode = await TestApi.ReadAsync<string>(await client.PostAsync("/api/Devices", bag), "deviceCode");
        var simCode = await TestApi.ReadAsync<string>(await client.PostAsync("/api/Devices", Phase5Api.SimWithPlan("WE", planId)), "deviceCode");
        Assert.Equal(HttpStatusCode.OK, (await client.PutAsync($"/api/Devices/by-code/{simCode}", TestApi.DeviceForm("Bag", serial: ""))).StatusCode);

        Assert.Equal(JsonValueKind.Null, (await Phase4Api.GetDeviceAsync(client, bagCode))["simPlanId"].ValueKind);
        Assert.Equal(JsonValueKind.Null, (await Phase4Api.GetDeviceAsync(client, simCode))["simPlanId"].ValueKind);
    }

    [Fact]
    public async Task SavingASimLineWithoutAPlan_ClearsIt()
    {
        var client = await _factory.CreateClientAsync();
        var planId = await Phase5Api.CreatePlanAsync(client, "Orange");
        var phone = Phase4Api.NewPhoneNumber();
        var code = await TestApi.ReadAsync<string>(await client.PostAsync("/api/Devices", Phase5Api.SimWithPlan("Orange", planId, phone)), "deviceCode");

        Assert.Equal(HttpStatusCode.OK, (await client.PutAsync($"/api/Devices/by-code/{code}", Phase5Api.SimWithPlan("Orange", null, phone))).StatusCode);

        var device = await Phase4Api.GetDeviceAsync(client, code);
        Assert.Equal(JsonValueKind.Null, device["simPlanId"].ValueKind);
        Assert.Null(device.Text("simPlanName"));
    }
}

[Collection(ApiCollection.Name)]
public class SimSerialTests
{
    private readonly ApiFactory _factory;

    public SimSerialTests(ApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task SimSerial_IsOptional_StoredNormalized_AndKeptOnUpdate()
    {
        var client = await _factory.CreateClientAsync();
        var serial = TestApi.Unique("iccid-");
        var phone = Phase4Api.NewPhoneNumber();

        var withSerial = await TestApi.ReadAsync<string>(await client.PostAsync("/api/Devices", Phase5Api.SimWithPlan("WE", null, phone, $"  {serial} ")), "deviceCode");
        var withoutSerial = await TestApi.ReadAsync<string>(await client.PostAsync("/api/Devices", Phase5Api.SimWithPlan("WE", null, serial: "  ")), "deviceCode");

        Assert.Equal(serial.ToUpperInvariant(), (await Phase4Api.GetDeviceAsync(client, withSerial)).Text("serialNumber"));
        Assert.Null((await Phase4Api.GetDeviceAsync(client, withoutSerial)).Text("serialNumber"));

        Assert.Equal(HttpStatusCode.OK, (await client.PutAsync($"/api/Devices/by-code/{withSerial}", Phase5Api.SimWithPlan("WE", null, phone, serial))).StatusCode);
        Assert.Equal(serial.ToUpperInvariant(), (await Phase4Api.GetDeviceAsync(client, withSerial)).Text("serialNumber"));
    }

    [Fact]
    public async Task DuplicateSimSerial_Returns409WithTheSameMessage_OnCreateAndUpdate()
    {
        var client = await _factory.CreateClientAsync();
        var serial = TestApi.Unique("SN-").ToUpperInvariant();
        var laptopCode = await TestApi.ReadAsync<string>(await client.PostAsync("/api/Devices", TestApi.DeviceForm("Laptop", serial: serial)), "deviceCode");
        await using (var db = _factory.CreateDbContext())
            await db.Devices.Where(x => x.DeviceCode == laptopCode).ExecuteUpdateAsync(s => s.SetProperty(x => x.DeviceName, "Owner laptop"));
        var simCode = await TestApi.ReadAsync<string>(await client.PostAsync("/api/Devices", Phase5Api.SimWithPlan("Orange", null)), "deviceCode");

        var create = await client.PostAsync("/api/Devices", Phase5Api.SimWithPlan("Orange", null, serial: serial.ToLowerInvariant()));
        var update = await client.PutAsync($"/api/Devices/by-code/{simCode}", Phase5Api.SimWithPlan("Orange", null, serial: serial));

        var expected = $"Serial number {serial} already exists on device {laptopCode} (Owner laptop)";
        Assert.Equal(HttpStatusCode.Conflict, create.StatusCode);
        Assert.Equal(expected, await TestApi.MessageAsync(create));
        Assert.Equal(HttpStatusCode.Conflict, update.StatusCode);
        Assert.Equal(expected, await TestApi.MessageAsync(update));
    }

    [Fact]
    public async Task SimSerial_IsInTheDevicesListSerialField()
    {
        var client = await _factory.CreateClientAsync();
        var serial = TestApi.Unique("ICC").ToUpperInvariant();
        var code = await TestApi.ReadAsync<string>(await client.PostAsync("/api/Devices", Phase5Api.SimWithPlan("Vodafone", null, serial: serial)), "deviceCode");

        var listed = (await client.GetFromJsonAsync<List<Dictionary<string, JsonElement>>>("/api/Devices"))!.Single(d => d["code"].GetString() == code);

        Assert.Equal(serial, listed.Text("serialNumber"));
        Assert.Equal(serial, listed.Text("serial"));
    }
}
