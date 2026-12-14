using System.Net;
using System.Net.Http.Json;
using AquaContour.Api.Contracts;
using AquaContour.Api.Domain;
using static AquaContour.Tests.ApiFixture;

namespace AquaContour.Tests;

/// <summary>Перевірка взаємодії API з клієнтами та базою даних.</summary>
[Collection(ApiCollection.Name)]
public class ApiTests(ApiFixture api)
{
    private static TelemetryBatchRequest Telemetry(double level) =>
        new([new ReadingRequest(Guid.NewGuid(), DateTimeOffset.UtcNow, level, 24, 40, 2.1)]);

    private static Task<HttpResponseMessage> SendCommand(
        HttpClient client, Guid circuitId, CircuitMode mode) =>
        client.PostAsJsonAsync($"/api/v1/circuits/{circuitId}/commands",
            new CommandRequest(mode), Json);

    [Fact]
    public async Task RequestWithoutToken_IsUnauthorized()
    {
        var response = await api.CreateClient().GetAsync("/api/v1/objects");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task WaterObject_SupportsCrud()
    {
        var (admin, objectId, _, _) = await api.CreateCircuitAsync();
        var url = $"/api/v1/objects/{objectId}";

        var updated = await ReadAsync<WaterObjectResponse>(await admin.PutAsJsonAsync(url,
            new WaterObjectRequest("Fountain", WaterObjectType.Fountain, null,
                "Europe/Kyiv", UnitSystem.Us), Json));
        var deleted = await admin.DeleteAsync(url);
        var missing = await admin.GetAsync(url);

        Assert.Equal("Fountain", updated.Name);
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task ForeignOrganization_CannotSeeObject()
    {
        var (_, objectId, circuitId, _) = await api.CreateCircuitAsync();
        var stranger = await api.CreateAdminAsync();

        var item = await stranger.GetAsync($"/api/v1/objects/{objectId}");
        var command = await SendCommand(stranger, circuitId, CircuitMode.Off);

        Assert.Equal(HttpStatusCode.NotFound, item.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, command.StatusCode);
    }

    [Fact]
    public async Task Technician_CannotManageUsers()
    {
        var admin = await api.CreateAdminAsync();
        var email = $"{Guid.NewGuid():N}@example.com";
        await ReadAsync<UserResponse>(await admin.PostAsJsonAsync("/api/v1/users",
            new CreateUserRequest(email, "Passw0rd!123", "Tech", UserRole.Technician), Json));

        var client = api.CreateClient();
        var token = await ReadAsync<TokenResponse>(await client.PostAsJsonAsync(
            "/api/v1/auth/login", new LoginRequest(email, "Passw0rd!123")));
        client.DefaultRequestHeaders.Authorization = new("Bearer", token.AccessToken);
        var response = await client.GetAsync("/api/v1/users");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task DeletedUser_LosesAccess()
    {
        var admin = await api.CreateAdminAsync();
        var email = $"{Guid.NewGuid():N}@example.com";
        var user = await ReadAsync<UserResponse>(await admin.PostAsJsonAsync("/api/v1/users",
            new CreateUserRequest(email, "Passw0rd!123", "Op", UserRole.Operator), Json));
        var client = api.CreateClient();
        var token = await ReadAsync<TokenResponse>(await client.PostAsJsonAsync(
            "/api/v1/auth/login", new LoginRequest(email, "Passw0rd!123")));
        client.DefaultRequestHeaders.Authorization = new("Bearer", token.AccessToken);

        await admin.DeleteAsync($"/api/v1/users/{user.Id}");
        var response = await client.GetAsync("/api/v1/objects");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task InvalidInput_IsRejected()
    {
        var (admin, objectId, _, _) = await api.CreateCircuitAsync();

        var response = await admin.PostAsJsonAsync($"/api/v1/objects/{objectId}/circuits",
            new CircuitRequest("", -1, 10, 0));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Command_GoesFromQueueToCompleted()
    {
        var (admin, _, circuitId, key) = await api.CreateCircuitAsync();
        var device = api.CreateDevice(key);
        var queued = await ReadAsync<CommandResponse>(
            await SendCommand(admin, circuitId, CircuitMode.Circulation));

        var taken = await ReadAsync<List<CommandResponse>>(
            await device.GetAsync("/api/v1/device/commands"));
        var done = await ReadAsync<CommandResponse>(await device.PostAsJsonAsync(
            $"/api/v1/device/commands/{queued.Id}/result",
            new CommandResultRequest(true, null)));
        var circuit = await ReadAsync<CircuitResponse>(
            await admin.GetAsync($"/api/v1/circuits/{circuitId}"));

        Assert.Equal(CommandStatus.Queued, queued.Status);
        Assert.Equal(CommandStatus.Accepted, Assert.Single(taken).Status);
        Assert.Equal(CommandStatus.Completed, done.Status);
        Assert.Equal(CircuitMode.Circulation, circuit.Mode);
    }

    [Fact]
    public async Task Command_IsRejected_WhenWaterIsLow()
    {
        var (admin, _, circuitId, key) = await api.CreateCircuitAsync();
        await api.CreateDevice(key)
            .PostAsJsonAsync("/api/v1/device/telemetry", Telemetry(level: 5));

        var command = await ReadAsync<CommandResponse>(
            await SendCommand(admin, circuitId, CircuitMode.Fountain));

        Assert.Equal(CommandStatus.Rejected, command.Status);
        Assert.Equal("Water level is too low.", command.FailureReason);
    }

    [Fact]
    public async Task RepeatedTelemetry_IsNotDuplicated()
    {
        var (admin, objectId, _, key) = await api.CreateCircuitAsync();
        var device = api.CreateDevice(key);
        var batch = Telemetry(level: 80);

        await device.PostAsJsonAsync("/api/v1/device/telemetry", batch);
        var repeated = await ReadAsync<TelemetryBatchResponse>(
            await device.PostAsJsonAsync("/api/v1/device/telemetry", batch));
        var statistics = await ReadAsync<StatisticsResponse>(
            await admin.GetAsync($"/api/v1/objects/{objectId}/statistics"));

        Assert.Equal(new TelemetryBatchResponse(0, 1), repeated);
        Assert.Equal(1, statistics.ReadingCount);
    }

    [Fact]
    public async Task OfflineReport_IsStoredOnce()
    {
        var (admin, objectId, _, _) = await api.CreateCircuitAsync();
        var task = await ReadAsync<ServiceTaskResponse>(await admin.PostAsJsonAsync(
            "/api/v1/service-tasks", new ServiceTaskRequest(
                objectId, "Clean filter", new DateOnly(2026, 12, 20), null), Json));
        var report = new ServiceReportRequest(Guid.NewGuid(), "Done",
            DateTimeOffset.UtcNow, [new ChecklistItemDto("Filter cleaned", true)],
            [new MeasurementDto("pH", 7.2, "pH")]);
        var url = $"/api/v1/service-tasks/{task.Id}/report";

        var first = await admin.PostAsJsonAsync(url, report);
        var second = await admin.PostAsJsonAsync(url, report);
        var stored = await ReadAsync<ServiceReportResponse>(await admin.GetAsync(url));

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Single(stored.Checklist);
        Assert.Single(stored.Measurements);
    }
}
