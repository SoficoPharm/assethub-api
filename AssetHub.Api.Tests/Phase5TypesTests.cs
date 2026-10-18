using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace AssetHub.Api.Tests;

/// <summary>Forms for the Tablet, USB Flash and USB Modem choice cards.</summary>
internal static class Phase5TypeForms
{
    public static MultipartFormDataContent Tablet(string brand = "Samsung", string model = "Tab S9", string? serial = null, string imei = "",
        params (string Name, string Value)[] extra) =>
        TestApi.Form(new[]
        {
            ("DeviceName", "Tablet"), ("DeviceType", "Tablet"), ("Brand", brand), ("Model", model),
            ("SerialNumber", serial ?? TestApi.Unique("TAB-")), ("ImeiSerial", imei), ("Ram", "8 GB"), ("Storage", "128 GB"),
            ("Status", "Available")
        }.Concat(extra).ToArray());

    public static MultipartFormDataContent UsbFlash(string brand = "Kingston", string capacity = "64 GB", string name = "", string serial = "",
        params (string Name, string Value)[] extra) =>
        TestApi.Form(new[]
        {
            ("DeviceName", name), ("DeviceType", "USB Flash"), ("Brand", brand), ("Storage", capacity),
            ("SerialNumber", serial), ("Status", "Available")
        }.Concat(extra).ToArray());

    public static MultipartFormDataContent UsbModem(string? imei = null, string? carrier = "Vodafone", string? phone = null, int? planId = null,
        string serial = "", string name = "", params (string Name, string Value)[] extra) =>
        TestApi.Form(new[]
        {
            ("DeviceName", name), ("DeviceType", "USB Modem"), ("Brand", "Huawei"), ("Model", "E3372"),
            ("ImeiSerial", imei ?? Phase4Api.NewImei()), ("SimCarrier", carrier ?? ""), ("PhoneNumber", phone ?? Phase4Api.NewPhoneNumber()),
            ("SimPlanId", planId?.ToString() ?? ""), ("SerialNumber", serial), ("Status", "Available")
        }.Concat(extra).ToArray());
}

[Collection(ApiCollection.Name)]
public class TabletTests
{
    private readonly ApiFactory _factory;

    public TabletTests(ApiFactory factory)
    {
        _factory = factory;
    }

    [Theory]
    [InlineData("", "Tab S9", "Brand is required for Tablet devices")]
    [InlineData("Samsung", " n/a ", "Model is required for Tablet devices")]
    public async Task BrandAndModel_AreRequired(string brand, string model, string message)
    {
        var client = await _factory.CreateClientAsync();

        var response = await client.PostAsync("/api/Devices", Phase5TypeForms.Tablet(brand, model));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(message, await TestApi.MessageAsync(response));
    }

    [Fact]
    public async Task Serial_IsRequired()
    {
        var client = await _factory.CreateClientAsync();

        var response = await client.PostAsync("/api/Devices", Phase5TypeForms.Tablet(serial: " "));

        Assert.Equal("Serial number is required for Tablet devices", await TestApi.MessageAsync(response));
    }

    [Fact]
    public async Task Imei_IsOptional_ButMustBe15DigitsWhenGiven()
    {
        var client = await _factory.CreateClientAsync();
        var imei = Phase4Api.NewImei();

        var none = await client.PostAsync("/api/Devices", Phase5TypeForms.Tablet());
        var invalid = await client.PostAsync("/api/Devices", Phase5TypeForms.Tablet(imei: "1234567890"));
        var valid = await TestApi.ReadAsync<string>(await client.PostAsync("/api/Devices", Phase5TypeForms.Tablet(imei: $"{imei[..5]} {imei[5..]}")), "deviceCode");

        Assert.Equal(HttpStatusCode.OK, none.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Equal("IMEI must be exactly 15 digits", await TestApi.MessageAsync(invalid));
        Assert.Equal(imei, (await Phase4Api.GetDeviceAsync(client, valid)).Text("imeiSerial"));
    }

    [Fact]
    public async Task Imei_IsUnique()
    {
        var client = await _factory.CreateClientAsync();
        var imei = Phase4Api.NewImei();
        var owner = await TestApi.ReadAsync<string>(await client.PostAsync("/api/Devices", Phase4Api.MobileForm(imei)), "deviceCode");

        var response = await client.PostAsync("/api/Devices", Phase5TypeForms.Tablet(imei: imei));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal($"IMEI {imei} already exists on {owner}", await TestApi.MessageAsync(response));
    }

    [Fact]
    public async Task KeepsScreenSize_AndDropsCarrierNumberAndPlan()
    {
        var client = await _factory.CreateClientAsync();
        var planId = await Phase5Api.CreatePlanAsync(client, "WE");

        var code = await TestApi.ReadAsync<string>(await client.PostAsync("/api/Devices", Phase5TypeForms.Tablet(extra: new[]
        {
            ("ScreenSizeInches", "11"), ("SimCarrier", "WE"), ("PhoneNumber", Phase4Api.NewPhoneNumber()), ("SimPlanId", planId.ToString())
        })), "deviceCode");

        var device = await Phase4Api.GetDeviceAsync(client, code);
        Assert.Equal(11m, device["screenSizeInches"].GetDecimal());
        Assert.Null(device.Text("simCarrier"));
        Assert.Null(device.Text("phoneNumber"));
        Assert.Equal(JsonValueKind.Null, device["simPlanId"].ValueKind);
    }
}

[Collection(ApiCollection.Name)]
public class UsbFlashTests
{
    private readonly ApiFactory _factory;

    public UsbFlashTests(ApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task EmptyName_IsGenerated_AndCapacityIsStoredAsStorage_WithoutASerial()
    {
        var client = await _factory.CreateClientAsync();

        var code = await TestApi.ReadAsync<string>(await client.PostAsync("/api/Devices", Phase5TypeForms.UsbFlash(" Kingston ", "128 GB")), "deviceCode");

        var device = await Phase4Api.GetDeviceAsync(client, code);
        Assert.Equal("Kingston 128 GB Flash", device.Text("name"));
        Assert.Equal("128 GB", device.Text("storage"));
        Assert.Equal("USB Flash", device.Text("type"));
        Assert.Null(device.Text("serialNumber"));
    }

    [Fact]
    public async Task GivenNameAndSerial_AreKept_AndTheSerialIsUnique()
    {
        var client = await _factory.CreateClientAsync();
        var serial = TestApi.Unique("FL-").ToUpperInvariant();

        var code = await TestApi.ReadAsync<string>(await client.PostAsync("/api/Devices", Phase5TypeForms.UsbFlash(name: "HR flash", serial: serial)), "deviceCode");
        var duplicate = await client.PostAsync("/api/Devices", Phase5TypeForms.UsbFlash(serial: serial.ToLowerInvariant()));

        var device = await Phase4Api.GetDeviceAsync(client, code);
        Assert.Equal("HR flash", device.Text("name"));
        Assert.Equal(serial, device.Text("serialNumber"));
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
    }

    [Theory]
    [InlineData("", "64 GB", "Brand is required for USB Flash devices")]
    [InlineData("Kingston", "", "Capacity is required for USB Flash devices")]
    [InlineData("Kingston", "N/A", "Capacity is required for USB Flash devices")]
    public async Task BrandAndCapacity_AreRequired(string brand, string capacity, string message)
    {
        var client = await _factory.CreateClientAsync();

        var response = await client.PostAsync("/api/Devices", Phase5TypeForms.UsbFlash(brand, capacity));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(message, await TestApi.MessageAsync(response));
    }

    [Fact]
    public async Task Update_ValidatesTheSameRules_AndDropsCarrierAndNumber()
    {
        var client = await _factory.CreateClientAsync();
        var code = await TestApi.ReadAsync<string>(await client.PostAsync("/api/Devices", Phase5TypeForms.UsbFlash()), "deviceCode");

        var noCapacity = await client.PutAsync($"/api/Devices/by-code/{code}", Phase5TypeForms.UsbFlash(capacity: " "));
        var ok = await client.PutAsync($"/api/Devices/by-code/{code}", Phase5TypeForms.UsbFlash(capacity: "1 TB",
            extra: new[] { ("SimCarrier", "Orange"), ("PhoneNumber", Phase4Api.NewPhoneNumber()) }));

        Assert.Equal("Capacity is required for USB Flash devices", await TestApi.MessageAsync(noCapacity));
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var device = await Phase4Api.GetDeviceAsync(client, code);
        Assert.Equal("Kingston 1 TB Flash", device.Text("name"));
        Assert.Null(device.Text("phoneNumber"));
    }
}

[Collection(ApiCollection.Name)]
public class UsbModemTests
{
    private readonly ApiFactory _factory;

    public UsbModemTests(ApiFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task Create_GeneratesTheName_KeepsBrandModelAndSim_AndNeedsNoSerial()
    {
        var client = await _factory.CreateClientAsync();
        var phone = Phase4Api.NewPhoneNumber();
        var imei = Phase4Api.NewImei();

        var code = await TestApi.ReadAsync<string>(await client.PostAsync("/api/Devices",
            Phase5TypeForms.UsbModem(imei, "orange", $"{phone[..3]} {phone[3..7]}-{phone[7..]}")), "deviceCode");

        var device = await Phase4Api.GetDeviceAsync(client, code);
        Assert.Equal($"Orange Modem - {phone}", device.Text("name"));
        Assert.Equal("Orange", device.Text("simCarrier"));
        Assert.Equal(phone, device.Text("phoneNumber"));
        Assert.Equal(imei, device.Text("imeiSerial"));
        Assert.Equal("Huawei", device.Text("brand"));
        Assert.Equal("E3372", device.Text("model"));
        Assert.Null(device.Text("serialNumber"));
    }

    [Theory]
    [InlineData("", "IMEI is required for USB Modem devices")]
    [InlineData("12345678901234", "IMEI must be exactly 15 digits")]
    [InlineData("1234567890123456", "IMEI must be exactly 15 digits")]
    public async Task Imei_IsRequired_With15Digits(string imei, string message)
    {
        var client = await _factory.CreateClientAsync();

        var response = await client.PostAsync("/api/Devices", Phase5TypeForms.UsbModem(imei));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(message, await TestApi.MessageAsync(response));
    }

    [Theory]
    [InlineData("", null, "Carrier is required for USB Modem devices")]
    [InlineData("Telecom", null, "Carrier must be one of: Vodafone, Orange, Etisalat, WE")]
    [InlineData("WE", " ", "Phone number is required for USB Modem devices")]
    [InlineData("WE", "01712345678", "Phone number must be a valid Egyptian mobile number: 11 digits starting with 010, 011, 012 or 015")]
    public async Task CarrierAndPhone_FollowTheSimLineRules(string carrier, string? phone, string message)
    {
        var client = await _factory.CreateClientAsync();

        var response = await client.PostAsync("/api/Devices", Phase5TypeForms.UsbModem(carrier: carrier, phone: phone));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(message, await TestApi.MessageAsync(response));
    }

    [Fact]
    public async Task PhoneNumber_IsUniqueAcrossSimLinesAndModems()
    {
        var client = await _factory.CreateClientAsync();
        var phone = Phase4Api.NewPhoneNumber();
        var simCode = await TestApi.ReadAsync<string>(await client.PostAsync("/api/Devices", Phase4Api.SimForm("WE", phone)), "deviceCode");
        var modemPhone = Phase4Api.NewPhoneNumber();
        var modemCode = await TestApi.ReadAsync<string>(await client.PostAsync("/api/Devices", Phase5TypeForms.UsbModem(phone: modemPhone)), "deviceCode");

        var modem = await client.PostAsync("/api/Devices", Phase5TypeForms.UsbModem(phone: phone));
        var sim = await client.PostAsync("/api/Devices", Phase4Api.SimForm("WE", modemPhone));

        Assert.Equal(HttpStatusCode.Conflict, modem.StatusCode);
        Assert.Equal($"Phone number {phone} already exists on {simCode}", await TestApi.MessageAsync(modem));
        Assert.Equal($"Phone number {modemPhone} already exists on {modemCode}", await TestApi.MessageAsync(sim));
    }

    [Fact]
    public async Task Imei_IsUniqueAcrossDevices()
    {
        var client = await _factory.CreateClientAsync();
        var imei = Phase4Api.NewImei();
        var mobile = await TestApi.ReadAsync<string>(await client.PostAsync("/api/Devices", Phase4Api.MobileForm(imei)), "deviceCode");

        var response = await client.PostAsync("/api/Devices", Phase5TypeForms.UsbModem(imei));

        Assert.Equal($"IMEI {imei} already exists on {mobile}", await TestApi.MessageAsync(response));
    }

    [Fact]
    public async Task Plan_MustMatchTheCarrier_AndIsReturned()
    {
        var client = await _factory.CreateClientAsync();
        var name = TestApi.Unique("Modem plan ");
        var planId = await Phase5Api.CreatePlanAsync(client, "Etisalat", name: name);

        var mismatch = await client.PostAsync("/api/Devices", Phase5TypeForms.UsbModem(carrier: "Vodafone", planId: planId));
        var code = await TestApi.ReadAsync<string>(await client.PostAsync("/api/Devices", Phase5TypeForms.UsbModem(carrier: "Etisalat", planId: planId)), "deviceCode");

        Assert.Equal($"Plan {name} is not a Vodafone plan", await TestApi.MessageAsync(mismatch));
        Assert.Equal(name, (await Phase4Api.GetDeviceAsync(client, code)).Text("simPlanName"));
    }

    [Fact]
    public async Task SimSerial_IsOptional_AndUnique()
    {
        var client = await _factory.CreateClientAsync();
        var serial = TestApi.Unique("MDM-").ToUpperInvariant();
        var owner = await TestApi.ReadAsync<string>(await client.PostAsync("/api/Devices", Phase5TypeForms.UsbModem(serial: serial)), "deviceCode");

        var duplicate = await client.PostAsync("/api/Devices", Phase5TypeForms.UsbModem(serial: serial));

        Assert.Equal(serial, (await Phase4Api.GetDeviceAsync(client, owner)).Text("serialNumber"));
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.StartsWith($"Serial number {serial} already exists on device {owner}", await TestApi.MessageAsync(duplicate));
    }

    [Fact]
    public async Task HardwareAndAccessories_AreNotKept()
    {
        var client = await _factory.CreateClientAsync();

        var code = await TestApi.ReadAsync<string>(await client.PostAsync("/api/Devices", Phase5TypeForms.UsbModem(extra: new[]
        {
            ("Ram", "8 GB"), ("Cpu", "ARM"), ("Printer", "true"), ("PrinterSerial", "PR"), ("ScreenSizeInches", "10")
        })), "deviceCode");

        await using var db = _factory.CreateDbContext();
        var device = await db.Devices.SingleAsync(x => x.DeviceCode == code);
        Assert.Equal("", device.Ram);
        Assert.Null(device.Cpu);
        Assert.False(device.Printer);
        Assert.Null(device.PrinterSerial);
        Assert.Null(device.ScreenSizeInches);
    }

    [Fact]
    public async Task ChangingAModemToAnotherType_ClearsCarrierNumberAndPlan()
    {
        var client = await _factory.CreateClientAsync();
        var planId = await Phase5Api.CreatePlanAsync(client, "Vodafone");
        var code = await TestApi.ReadAsync<string>(await client.PostAsync("/api/Devices", Phase5TypeForms.UsbModem(planId: planId)), "deviceCode");

        Assert.Equal(HttpStatusCode.OK, (await client.PutAsync($"/api/Devices/by-code/{code}", TestApi.DeviceForm("Bag", serial: ""))).StatusCode);

        var device = await Phase4Api.GetDeviceAsync(client, code);
        Assert.Null(device.Text("simCarrier"));
        Assert.Null(device.Text("phoneNumber"));
        Assert.Equal(JsonValueKind.Null, device["simPlanId"].ValueKind);
    }

    [Fact]
    public async Task PlanCount_IncludesModems_AndBlocksDelete()
    {
        var client = await _factory.CreateClientAsync();
        var planId = await Phase5Api.CreatePlanAsync(client, "WE");
        await TestApi.ReadAsync<string>(await client.PostAsync("/api/Devices", Phase5Api.SimWithPlan("WE", planId)), "deviceCode");
        await TestApi.ReadAsync<string>(await client.PostAsync("/api/Devices", Phase5TypeForms.UsbModem(carrier: "WE", planId: planId)), "deviceCode");

        var delete = await client.DeleteAsync($"/api/SimPlans/{planId}");

        Assert.Equal(2, (await Phase5Api.GetPlanAsync(client, planId))["simLinesCount"].GetInt32());
        Assert.Equal("This plan is used by 2 SIM lines. Deactivate it instead.", await TestApi.MessageAsync(delete));
    }
}
