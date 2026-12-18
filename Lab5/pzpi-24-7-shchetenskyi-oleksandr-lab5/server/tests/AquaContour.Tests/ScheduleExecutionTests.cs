using System.Net.Http.Json;
using AquaContour.Api.Contracts;
using AquaContour.Api.Domain;
using AquaContour.Api.Services;
using static AquaContour.Tests.ApiFixture;

namespace AquaContour.Tests;

/// <summary>Виконання тижневого розкладу фоновим моніторингом.</summary>
[Collection(ApiCollection.Name)]
public class ScheduleExecutionTests(ApiFixture api)
{
    private static (DayOfWeek Day, string Time) LocalMoment(TimeSpan shift)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Kyiv");
        var local = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, zone).DateTime + shift;
        return (local.DayOfWeek, local.ToString("HH:mm:ss"));
    }

    private static async Task AddScheduleAsync(
        HttpClient admin, Guid circuitId, TimeSpan shift, bool enabled = true)
    {
        var (day, time) = LocalMoment(shift);
        var response = await admin.PostAsJsonAsync($"/api/v1/circuits/{circuitId}/schedules",
            new { dayOfWeek = day.ToString(), startTime = time, durationMinutes = 5,
                mode = "Circulation", isEnabled = enabled });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
    }

    private async Task<MonitoringResult> RunMonitoringAsync()
    {
        var system = api.CreateClient();
        system.DefaultRequestHeaders.Add("X-System-Key", SystemKey);
        return await ReadAsync<MonitoringResult>(
            await system.PostAsJsonAsync("/api/v1/system/monitoring/run", new { }, Json));
    }

    private static Task<List<CommandResponse>> CommandsAsync(HttpClient admin, Guid circuitId) =>
        admin.GetAsync($"/api/v1/circuits/{circuitId}/commands")
            .ContinueWith(task => ReadAsync<List<CommandResponse>>(task.Result)).Unwrap();

    [Fact]
    public async Task DueSchedule_QueuesStartOnce()
    {
        var (admin, _, circuitId, _) = await api.CreateCircuitAsync();
        await AddScheduleAsync(admin, circuitId, TimeSpan.FromSeconds(-20));

        var first = await RunMonitoringAsync();
        var second = await RunMonitoringAsync();

        var command = Assert.Single(await CommandsAsync(admin, circuitId));
        Assert.Equal(CircuitMode.Circulation, command.Mode);
        Assert.Equal(CommandStatus.Queued, command.Status);
        Assert.True(first.ScheduledCommands >= 1);
        Assert.Equal(0, second.ScheduledCommands);
    }

    [Fact]
    public async Task DisabledOrFutureOrPastSchedules_DoNotFire()
    {
        var (admin, _, circuitId, _) = await api.CreateCircuitAsync();
        await AddScheduleAsync(admin, circuitId, TimeSpan.FromSeconds(-20), enabled: false);
        await AddScheduleAsync(admin, circuitId, TimeSpan.FromMinutes(30));
        await AddScheduleAsync(admin, circuitId, TimeSpan.FromMinutes(-10));

        await RunMonitoringAsync();

        Assert.Empty(await CommandsAsync(admin, circuitId));
    }
}
