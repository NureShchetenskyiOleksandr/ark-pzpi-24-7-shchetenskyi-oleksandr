using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using AquaContour.Api.Contracts;
using AquaContour.Api.Domain;
using AquaContour.Api.Services;
using AquaContour.Api.Services.Reports;
using static AquaContour.Tests.ApiFixture;

namespace AquaContour.Tests;

/// <summary>Бізнес-процеси та адміністрування через HTTP і PostgreSQL.</summary>
[Collection(ApiCollection.Name)]
public class BusinessLogicTests(ApiFixture api)
{
    private static ReadingRequest Reading(
        int secondsAgo, double level = 50, double flow = 40, double current = 2) =>
        new(Guid.NewGuid(), DateTimeOffset.UtcNow.AddSeconds(-secondsAgo),
            level, 24, flow, current);

    private static async Task SendAsync(HttpClient device, params ReadingRequest[] readings) =>
        await ReadAsync<TelemetryBatchResponse>(await device.PostAsJsonAsync(
            "/api/v1/device/telemetry", new TelemetryBatchRequest([.. readings])));

    private static Task<T> GetAsync<T>(HttpClient client, string url) =>
        client.GetAsync(url).ContinueWith(task => ReadAsync<T>(task.Result)).Unwrap();

    private static async Task<T> PostAsync<T>(HttpClient client, string url, object? body = null) =>
        await ReadAsync<T>(await client.PostAsJsonAsync(url, body ?? new { }, Json));

    [Fact]
    public async Task DryRun_RaisesAlert_StopsPump_AndBlocksRestart()
    {
        var (admin, _, circuitId, key) = await api.CreateCircuitAsync();
        var device = api.CreateDevice(key);

        await SendAsync(device, Reading(20, flow: 0), Reading(0, flow: 0));

        var alert = Assert.Single(await GetAsync<List<AlertResponse>>(admin, "/api/v1/alerts"));
        Assert.Equal(AlertType.DryRun, alert.Type);
        var commands = await GetAsync<List<CommandResponse>>(device, "/api/v1/device/commands");
        Assert.Equal(CircuitMode.EmergencyStop, Assert.Single(commands).Mode);

        var restart = await PostAsync<CommandResponse>(admin,
            $"/api/v1/circuits/{circuitId}/commands",
            new CommandRequest(CircuitMode.Circulation));
        Assert.Equal(CommandStatus.Rejected, restart.Status);
    }

    [Fact]
    public async Task SingleSensorSpike_IsFiltered_ButRealDropIsReported()
    {
        var (admin, _, _, key) = await api.CreateCircuitAsync();
        var device = api.CreateDevice(key);

        await SendAsync(device, Reading(30), Reading(20), Reading(10, level: 1));
        var afterSpike = await GetAsync<List<AlertResponse>>(admin, "/api/v1/alerts");
        await SendAsync(device, Reading(5, level: 5), Reading(0, level: 5));
        var afterDrop = await GetAsync<List<AlertResponse>>(admin, "/api/v1/alerts");

        Assert.Empty(afterSpike);
        Assert.Equal(AlertType.LowWaterLevel, Assert.Single(afterDrop).Type);
    }

    [Fact]
    public async Task StartWithoutFlowAndCurrent_IsNotConfirmed()
    {
        var (admin, _, circuitId, key) = await api.CreateCircuitAsync();
        var device = api.CreateDevice(key);
        var url = $"/api/v1/circuits/{circuitId}/commands";
        var command = await PostAsync<CommandResponse>(admin, url,
            new CommandRequest(CircuitMode.Circulation));
        await GetAsync<List<CommandResponse>>(device, "/api/v1/device/commands");
        await PostAsync<CommandResponse>(device,
            $"/api/v1/device/commands/{command.Id}/result",
            new CommandResultRequest(true, null));

        await SendAsync(device, Reading(-30, flow: 0, current: 0));

        var saved = (await GetAsync<List<CommandResponse>>(admin, url))
            .Single(item => item.Id == command.Id);
        Assert.Equal(CommandStatus.Failed, saved.Status);
    }

    [Fact]
    public async Task CalibrationThenAnomaly_ProducesWarningAndTask()
    {
        var (admin, _, circuitId, key) = await api.CreateCircuitAsync();
        var device = api.CreateDevice(key);
        await SendAsync(device, Reading(60), Reading(50), Reading(40));

        var calibration = await PostAsync<CalibrationResponse>(admin,
            $"/api/v1/circuits/{circuitId}/calibration");
        await SendAsync(device, Reading(10, current: 3), Reading(0, current: 3));
        var alert = Assert.Single(await GetAsync<List<AlertResponse>>(admin, "/api/v1/alerts"));
        var task = await PostAsync<ServiceTaskResponse>(admin,
            $"/api/v1/alerts/{alert.Id}/service-task", new AlertTaskRequest(null));
        var analytics = await GetAsync<AnalyticsResponse>(admin,
            $"/api/v1/circuits/{circuitId}/analytics");

        Assert.Equal(2, calibration.BaselineCurrentA);
        Assert.Equal(AlertType.CurrentAnomaly, alert.Type);
        Assert.Contains("CurrentAnomaly", task.Title);
        Assert.Equal(1, analytics.FailureCount);
        Assert.NotNull(analytics.MtbfHours);
    }

    [Fact]
    public async Task Draft_FallsBackToTemplate_AndNeedsSingleReview()
    {
        var (admin, _, _, key) = await api.CreateCircuitAsync();
        await SendAsync(api.CreateDevice(key), Reading(20, flow: 0), Reading(0, flow: 0));
        var alert = Assert.Single(await GetAsync<List<AlertResponse>>(admin, "/api/v1/alerts"));

        var draft = await PostAsync<DraftResponse>(admin,
            $"/api/v1/alerts/{alert.Id}/explanation");
        var review = $"/api/v1/drafts/{draft.Id}/review";
        var approved = await PostAsync<DraftResponse>(admin, review,
            new DraftReviewRequest(true, null));
        var again = await admin.PostAsJsonAsync(review, new DraftReviewRequest(false, null));

        Assert.Equal("template", draft.Generator);
        Assert.Contains("DryRun", draft.Text);
        Assert.Equal(DraftStatus.Approved, approved.Status);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
    }

    [Fact]
    public async Task Schedules_CannotOverlap()
    {
        var (admin, _, circuitId, _) = await api.CreateCircuitAsync();
        var url = $"/api/v1/circuits/{circuitId}/schedules";
        ScheduleRequest At(int hour, int minute) => new(DayOfWeek.Monday,
            new TimeOnly(hour, minute), 60, CircuitMode.Circulation);

        var first = await admin.PostAsJsonAsync(url, At(8, 0), Json);
        var overlapping = await admin.PostAsJsonAsync(url, At(8, 30), Json);
        var adjacent = await admin.PostAsJsonAsync(url, At(9, 0), Json);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, overlapping.StatusCode);
        Assert.Equal(HttpStatusCode.Created, adjacent.StatusCode);
    }

    [Fact]
    public async Task BlockedUser_LosesAccess_UntilUnblocked()
    {
        var admin = await api.CreateAdminAsync();
        var email = $"{Guid.NewGuid():N}@example.com";
        var user = await PostAsync<UserResponse>(admin, "/api/v1/users",
            new CreateUserRequest(email, "Passw0rd!123", "Tech", UserRole.Technician));
        var client = api.CreateClient();
        var login = new LoginRequest(email, "Passw0rd!123");
        var token = await PostAsync<TokenResponse>(client, "/api/v1/auth/login", login);
        client.DefaultRequestHeaders.Authorization = new("Bearer", token.AccessToken);

        await PostAsync<UserResponse>(admin, $"/api/v1/admin/users/{user.Id}/block");
        var blocked = await client.GetAsync("/api/v1/objects");
        await PostAsync<UserResponse>(admin, $"/api/v1/admin/users/{user.Id}/unblock");
        var restored = await client.GetAsync("/api/v1/objects");
        var forbidden = await client.GetAsync("/api/v1/admin/settings");

        Assert.Equal(HttpStatusCode.Unauthorized, blocked.StatusCode);
        Assert.Equal(HttpStatusCode.OK, restored.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
    }

    [Fact]
    public async Task Settings_AreValidated_Saved_AndLogged()
    {
        var admin = await api.CreateAdminAsync();
        const string url = "/api/v1/admin/settings";
        var current = await GetAsync<SettingsDto>(admin, url);

        var invalid = await admin.PutAsJsonAsync(url, current with { FilterWindow = 0 });
        await admin.PutAsJsonAsync(url, current with { DryRunSeconds = 30 });
        var saved = await GetAsync<SettingsDto>(admin, url);
        var audit = await GetAsync<AuditPage>(admin,
            "/api/v1/admin/audit-log?entity=OrganizationSettings");

        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Equal(30, saved.DryRunSeconds);
        Assert.Equal(1, audit.Total);
    }

    [Fact]
    public async Task ExportedData_CanBeImportedIntoAnotherOrganization()
    {
        var (admin, _, circuitId, _) = await api.CreateCircuitAsync();
        await admin.PostAsJsonAsync($"/api/v1/circuits/{circuitId}/schedules",
            new ScheduleRequest(DayOfWeek.Friday, new TimeOnly(7, 0), 30,
                CircuitMode.Fountain), Json);
        var export = await GetAsync<ExportDocument>(admin, "/api/v1/admin/export");
        var other = await api.CreateAdminAsync();

        var first = await PostAsync<ImportResult>(other, "/api/v1/admin/import", export);
        var second = await PostAsync<ImportResult>(other, "/api/v1/admin/import", export);
        var copy = await GetAsync<ExportDocument>(other, "/api/v1/admin/export");

        Assert.Equal(new ImportResult(1, 0), first);
        Assert.Equal(new ImportResult(0, 1), second);
        Assert.Single(copy.Objects[0].Circuits[0].Schedules);
    }

    [Fact]
    public async Task Certificate_IsRegisteredAndRevoked()
    {
        var admin = await api.CreateAdminAsync();
        using var rsa = RSA.Create(2048);
        var request = new System.Security.Cryptography.X509Certificates.CertificateRequest(
            "CN=esp32-pool", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(10));

        var saved = await PostAsync<CertificateResponse>(admin, "/api/v1/certificates",
            new Api.Contracts.CertificateRequest("ESP32", certificate.ExportCertificatePem()));
        var revoked = await PostAsync<CertificateResponse>(admin,
            $"/api/v1/certificates/{saved.Id}/revoke");
        var withKey = await admin.PostAsJsonAsync("/api/v1/certificates",
            new Api.Contracts.CertificateRequest("Key", rsa.ExportPkcs8PrivateKeyPem()));

        Assert.Equal("ExpiresSoon", saved.State);
        Assert.Equal("Revoked", revoked.State);
        Assert.Equal(HttpStatusCode.BadRequest, withKey.StatusCode);
    }

    [Fact]
    public async Task RotatedKey_ReplacesOldOne()
    {
        var (admin, _, circuitId, oldKey) = await api.CreateCircuitAsync();

        var rotated = await PostAsync<ControllerResponse>(admin,
            $"/api/v1/circuits/{circuitId}/controller/key");
        var old = await api.CreateDevice(oldKey).GetAsync("/api/v1/device/commands");
        var fresh = await api.CreateDevice(rotated.DeviceKey).GetAsync("/api/v1/device/commands");

        Assert.Equal(HttpStatusCode.Unauthorized, old.StatusCode);
        Assert.Equal(HttpStatusCode.OK, fresh.StatusCode);
    }

    [Fact]
    public async Task SystemEndpoints_NeedSystemKey_AndMonitoringRuns()
    {
        var admin = await api.CreateAdminAsync();
        var system = api.CreateClient();
        system.DefaultRequestHeaders.Add("X-System-Key", SystemKey);

        var denied = await admin.GetAsync("/api/v1/system/status");
        var status = await GetAsync<SystemStatusResponse>(system, "/api/v1/system/status");
        await PostAsync<MonitoringResult>(system, "/api/v1/system/monitoring/run");
        var logs = await system.GetAsync("/api/v1/system/logs?level=Warning");

        Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);
        Assert.True(status.DatabaseSizeBytes > 0);
        Assert.Equal(HttpStatusCode.OK, logs.StatusCode);
    }
}
