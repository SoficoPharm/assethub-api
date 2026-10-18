using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AssetHub.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace AssetHub.Api.Tests;

internal static class Phase4Api
{
    private static long _next = Random.Shared.NextInt64(10_000_000);

    /// <summary>A new valid IMEI (15 digits), different on every call.</summary>
    public static string NewImei() => "35" + (Interlocked.Increment(ref _next) % 10_000_000_000_000).ToString("D13");

    /// <summary>A new valid Egyptian mobile number (010 + 8 digits), different on every call.</summary>
    public static string NewPhoneNumber() => "010" + (Interlocked.Increment(ref _next) % 100_000_000).ToString("D8");

    public static MultipartFormDataContent SimForm(string? carrier = "Vodafone", string? phoneNumber = null, string name = "",
        params (string Name, string Value)[] extra) =>
        TestApi.Form(new[]
        {
            ("DeviceName", name),
            ("DeviceType", "SIM Line"),
            ("SimCarrier", carrier ?? ""),
            ("PhoneNumber", phoneNumber ?? NewPhoneNumber()),
            ("Status", "Available")
        }.Concat(extra).ToArray());

    public static MultipartFormDataContent MobileForm(string? imei = null, string brand = "Samsung", string model = "Galaxy A55",
        string serial = "", string name = "Phone") =>
        TestApi.Form(
            ("DeviceName", name),
            ("DeviceType", "Mobile"),
            ("Brand", brand),
            ("Model", model),
            ("ImeiSerial", imei ?? NewImei()),
            ("SerialNumber", serial),
            ("Ram", "8 GB"),
            ("Storage", "256 GB"),
            ("Status", "Available"));

    public static async Task<Dictionary<string, JsonElement>> GetDeviceAsync(HttpClient client, string code) =>
        (await client.GetFromJsonAsync<Dictionary<string, JsonElement>>($"/api/Devices/by-code/{code}"))!;

    public static string? Text(this Dictionary<string, JsonElement> device, string key) =>
        device[key].ValueKind == JsonValueKind.Null ? null : device[key].GetString();
}

[Collection(ApiCollection.Name)]
public class DevicesListEmployeeIdTests
{
    private readonly ApiFactory _factory;

    public DevicesListEmployeeIdTests(ApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task List_ReturnsTheAssignedEmployeesId_AndNullWhenUnassigned()
    {
        var client = await _factory.CreateClientAsync();
        var employeeId = TestApi.Unique("E-");
        var userId = await TestApi.ReadAsync<int>(await client.PostAsync("/api/Users", TestApi.EmployeeForm("Holder", "", employeeId)), "id");
        var assignedCode = await TestApi.ReadAsync<string>(await client.PostAsync("/api/Devices", TestApi.DeviceForm("Laptop")), "deviceCode");
        var freeCode = await TestApi.ReadAsync<string>(await client.PostAsync("/api/Devices", TestApi.DeviceForm("Laptop")), "deviceCode");

        int deviceId;
        await using (var db = _factory.CreateDbContext())
            deviceId = await db.Devices.Where(x => x.DeviceCode == assignedCode).Select(x => x.Id).SingleAsync();
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/Assignments", new { userId, deviceId })).StatusCode);

        var devices = await client.GetFromJsonAsync<List<Dictionary<string, JsonElement>>>("/api/Devices");

        Assert.Equal(employeeId, devices!.Single(d => d["code"].GetString() == assignedCode).Text("employeeId"));
        Assert.Null(devices!.Single(d => d["code"].GetString() == freeCode).Text("employeeId"));
        Assert.Equal(employeeId, (await Phase4Api.GetDeviceAsync(client, assignedCode)).Text("employeeId"));
    }
}

[Collection(ApiCollection.Name)]
public class AccessoryTests
{
    private readonly ApiFactory _factory;

    public AccessoryTests(ApiFactory factory)
    {
        _factory = factory;
    }

    private static MultipartFormDataContent WithAccessories(params (string Name, string Value)[] accessories)
    {
        var form = TestApi.DeviceForm("Desktop");
        foreach (var (name, value) in accessories)
            form.Add(new StringContent(value), name);
        return form;
    }

    [Fact]
    public async Task CheckedAccessories_KeepTheirTrimmedSerials_AndAreReturned()
    {
        var client = await _factory.CreateClientAsync();

        var code = await TestApi.ReadAsync<string>(await client.PostAsync("/api/Devices", WithAccessories(
            ("Printer", "true"), ("PrinterSerial", " PR-1 "),
            ("Scanner", "true"), ("ScannerSerial", ""),
            ("Headphone", "true"), ("HeadphoneSerial", "HP-9"))), "deviceCode");

        var device = await Phase4Api.GetDeviceAsync(client, code);
        Assert.True(device["printer"].GetBoolean());
        Assert.True(device["scanner"].GetBoolean());
        Assert.True(device["headphone"].GetBoolean());
        Assert.Equal("PR-1", device.Text("printerSerial"));
        Assert.Null(device.Text("scannerSerial"));
        Assert.Equal("HP-9", device.Text("headphoneSerial"));

        var listed = (await client.GetFromJsonAsync<List<Dictionary<string, JsonElement>>>("/api/Devices"))!.Single(d => d["code"].GetString() == code);
        Assert.Equal("HP-9", listed.Text("headphoneSerial"));
    }

    [Fact]
    public async Task UncheckedAccessory_DropsItsSerial_OnCreateAndUpdate()
    {
        var client = await _factory.CreateClientAsync();
        var code = await TestApi.ReadAsync<string>(await client.PostAsync("/api/Devices", WithAccessories(
            ("Headphone", "false"), ("HeadphoneSerial", "HP-IGNORED"))), "deviceCode");
        Assert.Null((await Phase4Api.GetDeviceAsync(client, code)).Text("headphoneSerial"));

        Assert.Equal(HttpStatusCode.OK, (await client.PutAsync($"/api/Devices/by-code/{code}", WithAccessories(
            ("Headphone", "true"), ("HeadphoneSerial", "HP-1")))).StatusCode);
        Assert.Equal("HP-1", (await Phase4Api.GetDeviceAsync(client, code)).Text("headphoneSerial"));

        Assert.Equal(HttpStatusCode.OK, (await client.PutAsync($"/api/Devices/by-code/{code}", WithAccessories(
            ("Headphone", "false"), ("HeadphoneSerial", "HP-1")))).StatusCode);
        var device = await Phase4Api.GetDeviceAsync(client, code);
        Assert.False(device["headphone"].GetBoolean());
        Assert.Null(device.Text("headphoneSerial"));
    }

    [Fact]
    public async Task AccessorySerial_LongerThan100_Returns400()
    {
        var client = await _factory.CreateClientAsync();

        var response = await client.PostAsync("/api/Devices", WithAccessories(("Printer", "true"), ("PrinterSerial", new string('P', 101))));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Printer serial number can be at most 100 characters", await TestApi.MessageAsync(response));
    }
}

[Collection(ApiCollection.Name)]
public class SimLineTests
{
    private readonly ApiFactory _factory;

    public SimLineTests(ApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Create_NormalizesTheNumber_GeneratesTheName_AndNeedsNoSerial()
    {
        var client = await _factory.CreateClientAsync();
        var phone = Phase4Api.NewPhoneNumber();
        var typed = $" {phone[..3]} {phone[3..7]}-{phone[7..]} ";

        var code = await TestApi.ReadAsync<string>(await client.PostAsync("/api/Devices", Phase4Api.SimForm("orange", typed)), "deviceCode");

        var device = await Phase4Api.GetDeviceAsync(client, code);
        Assert.Equal(phone, device.Text("phoneNumber"));
        Assert.Equal("Orange", device.Text("simCarrier"));
        Assert.Equal($"Orange - {phone}", device.Text("name"));
        Assert.Equal("SIM Line", device.Text("type"));
        Assert.Null(device.Text("serialNumber"));
        Assert.Equal(phone, device.Text("serial"));
    }

    [Fact]
    public async Task Create_KeepsAGivenName()
    {
        var client = await _factory.CreateClientAsync();

        var code = await TestApi.ReadAsync<string>(await client.PostAsync("/api/Devices", Phase4Api.SimForm("WE", name: " Sales line ")), "deviceCode");

        Assert.Equal("Sales line", (await Phase4Api.GetDeviceAsync(client, code)).Text("name"));
    }

    [Fact]
    public async Task Create_IgnoresSerialHardwareAndAccessories()
    {
        var client = await _factory.CreateClientAsync();

        var code = await TestApi.ReadAsync<string>(await client.PostAsync("/api/Devices", Phase4Api.SimForm("Etisalat", extra: new[]
        {
            ("SerialNumber", TestApi.Unique("SN-")), ("ImeiSerial", Phase4Api.NewImei()), ("Ram", "8 GB"), ("Storage", "64 GB"),
            ("Cpu", "ARM"), ("Brand", "Nokia"), ("Printer", "true"), ("PrinterSerial", "PR-1"), ("ScreenSizeInches", "6.1")
        })), "deviceCode");

        await using var db = _factory.CreateDbContext();
        var device = await db.Devices.SingleAsync(x => x.DeviceCode == code);
        Assert.Null(device.SerialNumber);
        Assert.Null(device.ImeiSerial);
        Assert.Equal("", device.Ram);
        Assert.Equal("", device.Storage);
        Assert.Null(device.Cpu);
        Assert.Equal("", device.Brand);
        Assert.False(device.Printer);
        Assert.Null(device.PrinterSerial);
        Assert.Null(device.ScreenSizeInches);
    }

    [Theory]
    [InlineData(null, "Carrier is required for SIM Line devices")]
    [InlineData("  ", "Carrier is required for SIM Line devices")]
    [InlineData("Telecom", "Carrier must be one of: Vodafone, Orange, Etisalat, WE")]
    public async Task InvalidCarrier_Returns400(string? carrier, string message)
    {
        var client = await _factory.CreateClientAsync();

        var response = await client.PostAsync("/api/Devices", Phase4Api.SimForm(carrier));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(message, await TestApi.MessageAsync(response));
    }

    [Theory]
    [InlineData("010")]
    [InlineData("011")]
    [InlineData("012")]
    [InlineData("015")]
    public async Task EveryEgyptianMobilePrefix_IsAccepted(string prefix)
    {
        var client = await _factory.CreateClientAsync();
        var phone = prefix + Phase4Api.NewPhoneNumber()[3..];

        var response = await client.PostAsync("/api/Devices", Phase4Api.SimForm("Vodafone", phone));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("", "Phone number is required for SIM Line devices")]
    [InlineData(" - ", "Phone number is required for SIM Line devices")]
    [InlineData("0101234567", "Phone number must be a valid Egyptian mobile number: 11 digits starting with 010, 011, 012 or 015")]
    [InlineData("010123456789", "Phone number must be a valid Egyptian mobile number: 11 digits starting with 010, 011, 012 or 015")]
    [InlineData("01312345678", "Phone number must be a valid Egyptian mobile number: 11 digits starting with 010, 011, 012 or 015")]
    [InlineData("+201012345678", "Phone number must be a valid Egyptian mobile number: 11 digits starting with 010, 011, 012 or 015")]
    [InlineData("0101234567a", "Phone number must be a valid Egyptian mobile number: 11 digits starting with 010, 011, 012 or 015")]
    [InlineData("010.1234.5678", "Phone number must be a valid Egyptian mobile number: 11 digits starting with 010, 011, 012 or 015")]
    public async Task InvalidPhoneNumber_Returns400(string phone, string message)
    {
        var client = await _factory.CreateClientAsync();

        var response = await client.PostAsync("/api/Devices", Phase4Api.SimForm("Vodafone", phone));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(message, await TestApi.MessageAsync(response));
    }

    [Fact]
    public async Task DuplicateNumber_Returns409_OnCreateAndUpdate_ButKeepingItsOwnNumberSucceeds()
    {
        var client = await _factory.CreateClientAsync();
        var phone = Phase4Api.NewPhoneNumber();
        var ownerCode = await TestApi.ReadAsync<string>(await client.PostAsync("/api/Devices", Phase4Api.SimForm("Vodafone", phone)), "deviceCode");
        var otherPhone = Phase4Api.NewPhoneNumber();
        var otherCode = await TestApi.ReadAsync<string>(await client.PostAsync("/api/Devices", Phase4Api.SimForm("Orange", otherPhone)), "deviceCode");

        var create = await client.PostAsync("/api/Devices", Phase4Api.SimForm("WE", $"{phone[..3]} {phone[3..]}"));
        var update = await client.PutAsync($"/api/Devices/by-code/{otherCode}", Phase4Api.SimForm("Orange", phone));
        var keep = await client.PutAsync($"/api/Devices/by-code/{ownerCode}", Phase4Api.SimForm("Vodafone", phone, "Renamed"));

        Assert.Equal(HttpStatusCode.Conflict, create.StatusCode);
        Assert.Equal($"Phone number {phone} already exists on {ownerCode}", await TestApi.MessageAsync(create));
        Assert.Equal(HttpStatusCode.Conflict, update.StatusCode);
        Assert.Equal($"Phone number {phone} already exists on {ownerCode}", await TestApi.MessageAsync(update));
        Assert.Equal(HttpStatusCode.OK, keep.StatusCode);
    }

    [Fact]
    public async Task Update_ValidatesTheSameRules()
    {
        var client = await _factory.CreateClientAsync();
        var code = await TestApi.ReadAsync<string>(await client.PostAsync("/api/Devices", Phase4Api.SimForm()), "deviceCode");

        var noCarrier = await client.PutAsync($"/api/Devices/by-code/{code}", Phase4Api.SimForm(""));
        var badNumber = await client.PutAsync($"/api/Devices/by-code/{code}", Phase4Api.SimForm("WE", "01912345678"));

        Assert.Equal("Carrier is required for SIM Line devices", await TestApi.MessageAsync(noCarrier));
        Assert.Equal(HttpStatusCode.BadRequest, badNumber.StatusCode);
    }

    [Fact]
    public async Task ChangingTypeAwayFromSimLine_ClearsCarrierAndNumber()
    {
        var client = await _factory.CreateClientAsync();
        var code = await TestApi.ReadAsync<string>(await client.PostAsync("/api/Devices", Phase4Api.SimForm()), "deviceCode");

        Assert.Equal(HttpStatusCode.OK, (await client.PutAsync($"/api/Devices/by-code/{code}", TestApi.DeviceForm("Bag", serial: ""))).StatusCode);

        var device = await Phase4Api.GetDeviceAsync(client, code);
        Assert.Null(device.Text("phoneNumber"));
        Assert.Null(device.Text("simCarrier"));
    }

    [Fact]
    public async Task Database_RejectsADuplicateNumber()
    {
        var phone = Phase4Api.NewPhoneNumber();
        await using var db = _factory.CreateDbContext();
        db.Devices.Add(new Device { DeviceCode = TestApi.Unique("P1-"), DeviceName = "A", DeviceType = "SIM Line", PhoneNumber = phone });
        db.Devices.Add(new Device { DeviceCode = TestApi.Unique("P2-"), DeviceName = "B", DeviceType = "SIM Line", PhoneNumber = phone });

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }
}

[Collection(ApiCollection.Name)]
public class MobileTests
{
    private readonly ApiFactory _factory;

    public MobileTests(ApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Create_WithoutSerial_StoresTheImeiWithoutSpaces()
    {
        var client = await _factory.CreateClientAsync();
        var imei = Phase4Api.NewImei();

        var code = await TestApi.ReadAsync<string>(await client.PostAsync("/api/Devices",
            Phase4Api.MobileForm($" {imei[..5]} {imei[5..10]}\t{imei[10..]} ")), "deviceCode");

        var device = await Phase4Api.GetDeviceAsync(client, code);
        Assert.Equal(imei, device.Text("imeiSerial"));
        Assert.Null(device.Text("serialNumber"));
        Assert.Equal("Mobile", device.Text("type"));
    }

    [Theory]
    [InlineData("", "Galaxy", "Brand is required for Mobile devices")]
    [InlineData("N/A", "Galaxy", "Brand is required for Mobile devices")]
    [InlineData("Samsung", " ", "Model is required for Mobile devices")]
    [InlineData("Samsung", "n/a", "Model is required for Mobile devices")]
    public async Task MissingBrandOrModel_Returns400(string brand, string model, string message)
    {
        var client = await _factory.CreateClientAsync();

        var response = await client.PostAsync("/api/Devices", Phase4Api.MobileForm(brand: brand, model: model));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(message, await TestApi.MessageAsync(response));
    }

    [Theory]
    [InlineData("", "IMEI is required for Mobile devices")]
    [InlineData("   ", "IMEI is required for Mobile devices")]
    [InlineData("35123456789012", "IMEI must be exactly 15 digits")]
    [InlineData("3512345678901234", "IMEI must be exactly 15 digits")]
    [InlineData("35123456789012A", "IMEI must be exactly 15 digits")]
    [InlineData("35-123456789012", "IMEI must be exactly 15 digits")]
    public async Task InvalidImei_Returns400(string imei, string message)
    {
        var client = await _factory.CreateClientAsync();

        var response = await client.PostAsync("/api/Devices", Phase4Api.MobileForm(imei));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(message, await TestApi.MessageAsync(response));
    }

    [Fact]
    public async Task DuplicateImei_Returns409_OnCreateAndUpdate_ButKeepingItsOwnImeiSucceeds()
    {
        var client = await _factory.CreateClientAsync();
        var imei = Phase4Api.NewImei();
        var ownerCode = await TestApi.ReadAsync<string>(await client.PostAsync("/api/Devices", Phase4Api.MobileForm(imei)), "deviceCode");
        var otherCode = await TestApi.ReadAsync<string>(await client.PostAsync("/api/Devices", Phase4Api.MobileForm()), "deviceCode");

        var create = await client.PostAsync("/api/Devices", Phase4Api.MobileForm($"{imei[..7]} {imei[7..]}"));
        var update = await client.PutAsync($"/api/Devices/by-code/{otherCode}", Phase4Api.MobileForm(imei));
        var keep = await client.PutAsync($"/api/Devices/by-code/{ownerCode}", Phase4Api.MobileForm(imei, name: "Renamed"));

        Assert.Equal(HttpStatusCode.Conflict, create.StatusCode);
        Assert.Equal($"IMEI {imei} already exists on {ownerCode}", await TestApi.MessageAsync(create));
        Assert.Equal(HttpStatusCode.Conflict, update.StatusCode);
        Assert.Equal($"IMEI {imei} already exists on {ownerCode}", await TestApi.MessageAsync(update));
        Assert.Equal(HttpStatusCode.OK, keep.StatusCode);
    }

    [Fact]
    public async Task Imei_IsUniqueAcrossAllDeviceTypes()
    {
        var client = await _factory.CreateClientAsync();
        var imei = Phase4Api.NewImei();
        var mobileCode = await TestApi.ReadAsync<string>(await client.PostAsync("/api/Devices", Phase4Api.MobileForm(imei)), "deviceCode");

        var tablet = TestApi.DeviceForm("Tablet");
        tablet.Add(new StringContent(imei), "ImeiSerial");
        var response = await client.PostAsync("/api/Devices", tablet);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal($"IMEI {imei} already exists on {mobileCode}", await TestApi.MessageAsync(response));
    }

    [Fact]
    public async Task Update_ValidatesTheSameRules()
    {
        var client = await _factory.CreateClientAsync();
        var code = await TestApi.ReadAsync<string>(await client.PostAsync("/api/Devices", Phase4Api.MobileForm()), "deviceCode");

        var noImei = await client.PutAsync($"/api/Devices/by-code/{code}", Phase4Api.MobileForm(""));
        var noBrand = await client.PutAsync($"/api/Devices/by-code/{code}", Phase4Api.MobileForm(brand: ""));

        Assert.Equal("IMEI is required for Mobile devices", await TestApi.MessageAsync(noImei));
        Assert.Equal("Brand is required for Mobile devices", await TestApi.MessageAsync(noBrand));
    }

    [Fact]
    public async Task SerialIsOptional_ButStillUnique()
    {
        var client = await _factory.CreateClientAsync();
        var serial = TestApi.Unique("SN-").ToUpperInvariant();
        var laptopCode = await TestApi.ReadAsync<string>(await client.PostAsync("/api/Devices", TestApi.DeviceForm("Laptop", serial: serial)), "deviceCode");

        var response = await client.PostAsync("/api/Devices", Phase4Api.MobileForm(serial: serial));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.StartsWith($"Serial number {serial} already exists on device {laptopCode}", await TestApi.MessageAsync(response));
    }

    [Fact]
    public async Task OtherTypes_StillNeedASerial()
    {
        var client = await _factory.CreateClientAsync();

        var response = await client.PostAsync("/api/Devices", TestApi.DeviceForm("Tablet", serial: ""));

        Assert.Equal("Serial number is required for Tablet devices", await TestApi.MessageAsync(response));
    }

    [Fact]
    public async Task Database_RejectsADuplicateImei()
    {
        var imei = Phase4Api.NewImei();
        await using var db = _factory.CreateDbContext();
        db.Devices.Add(new Device { DeviceCode = TestApi.Unique("I1-"), DeviceName = "A", DeviceType = "Mobile", ImeiSerial = imei });
        db.Devices.Add(new Device { DeviceCode = TestApi.Unique("I2-"), DeviceName = "B", DeviceType = "Mobile", ImeiSerial = imei });

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }
}
