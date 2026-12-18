using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using AquaContour.Api.Contracts;
using static AquaContour.Tests.ApiFixture;

namespace AquaContour.Tests;

/// <summary>Налаштування та оновлення мікропрограми для IoT-клієнта.</summary>
[Collection(ApiCollection.Name)]
public class FirmwareTests(ApiFixture api)
{
    private static async Task<FirmwareReleaseResponse> UploadAsync(
        HttpClient admin, string version, byte[] image) =>
        await ReadAsync<FirmwareReleaseResponse>(await admin.PostAsJsonAsync(
            "/api/v1/firmware", new FirmwareUploadRequest(version, Convert.ToBase64String(image)),
            Json));

    [Fact]
    public async Task Config_ReturnsCircuitThresholds_AndStoresReportedVersion()
    {
        var (admin, _, circuitId, key) = await api.CreateCircuitAsync();
        var device = api.CreateDevice(key);

        var config = await ReadAsync<DeviceConfigResponse>(
            await device.GetAsync("/api/v1/device/config?firmwareVersion=1.0.0"));

        Assert.Equal(circuitId, config.CircuitId);
        Assert.Equal(3, config.LevelHysteresisCm);
        Assert.Null(config.Update);
        var circuit = await ReadAsync<CircuitResponse>(
            await admin.GetAsync($"/api/v1/circuits/{circuitId}"));
        Assert.Equal("1.0.0", circuit.ControllerFirmwareVersion);
    }

    [Fact]
    public async Task NewerRelease_IsOffered_WithChecksum_AndCanBeDownloaded()
    {
        var (admin, _, _, key) = await api.CreateCircuitAsync();
        var device = api.CreateDevice(key);
        var image = RandomNumberGenerator.GetBytes(2048);
        await UploadAsync(admin, "1.1.0", image);
        await UploadAsync(admin, "1.0.5", RandomNumberGenerator.GetBytes(64));

        var config = await ReadAsync<DeviceConfigResponse>(
            await device.GetAsync("/api/v1/device/config?firmwareVersion=1.0.0"));
        var download = await device.GetAsync("/api/v1/device/firmware/1.1.0");

        Assert.Equal("1.1.0", config.Update!.Version);
        Assert.Equal(2048, config.Update.SizeBytes);
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        var bytes = await download.Content.ReadAsByteArrayAsync();
        Assert.Equal(config.Update.Sha256,
            Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant());
    }

    [Fact]
    public async Task UpToDateDevice_GetsNoOffer_AndWithdrawnReleaseIsHidden()
    {
        var (admin, _, _, key) = await api.CreateCircuitAsync();
        var device = api.CreateDevice(key);
        var release = await UploadAsync(admin, "2.0.0", [1, 2, 3]);

        var current = await ReadAsync<DeviceConfigResponse>(
            await device.GetAsync("/api/v1/device/config?firmwareVersion=2.0.0"));
        await admin.PostAsync($"/api/v1/firmware/{release.Id}/withdraw", null);
        var afterWithdraw = await ReadAsync<DeviceConfigResponse>(
            await device.GetAsync("/api/v1/device/config?firmwareVersion=1.0.0"));
        var download = await device.GetAsync("/api/v1/device/firmware/2.0.0");

        Assert.Null(current.Update);
        Assert.Null(afterWithdraw.Update);
        Assert.Equal(HttpStatusCode.NotFound, download.StatusCode);
    }

    [Fact]
    public async Task Upload_RejectsBadVersion_BadImage_AndDuplicates()
    {
        var admin = await api.CreateAdminAsync();
        await UploadAsync(admin, "3.0.0", [9]);

        var badVersion = await admin.PostAsJsonAsync("/api/v1/firmware",
            new FirmwareUploadRequest("latest", Convert.ToBase64String([1])));
        var badImage = await admin.PostAsJsonAsync("/api/v1/firmware",
            new FirmwareUploadRequest("3.0.1", "not base64!"));
        var duplicate = await admin.PostAsJsonAsync("/api/v1/firmware",
            new FirmwareUploadRequest("3.0.0", Convert.ToBase64String([1])));

        Assert.Equal(HttpStatusCode.BadRequest, badVersion.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, badImage.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
    }

    [Fact]
    public async Task DeviceEndpoints_RequireKey()
    {
        var anonymous = api.CreateClient();

        var config = await anonymous.GetAsync("/api/v1/device/config");
        var image = await anonymous.GetAsync("/api/v1/device/firmware/1.0.0");

        Assert.Equal(HttpStatusCode.Unauthorized, config.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, image.StatusCode);
    }
}

/// <summary>Перевірка живості без автентифікації.</summary>
[Collection(ApiCollection.Name)]
public class HealthTests(ApiFixture api)
{
    [Fact]
    public async Task Health_IsAnonymous_AndReportsDatabase()
    {
        var response = await api.CreateClient().GetAsync("/health");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("\"database\":\"up\"", body);
    }
}
