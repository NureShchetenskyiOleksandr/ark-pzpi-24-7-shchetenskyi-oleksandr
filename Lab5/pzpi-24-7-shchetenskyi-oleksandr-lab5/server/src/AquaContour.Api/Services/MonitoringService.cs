using AquaContour.Api.Data;
using AquaContour.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace AquaContour.Api.Services;

/// <summary>Результат одного проходу фонового моніторингу.</summary>
public record MonitoringResult(
    int ExpiredCommands, int NewAlerts, int StoppedByTimeLimit, int PurgedReadings,
    int ScheduledCommands = 0);

/// <summary>Періодичні перевірки, які не залежать від запитів клієнтів.</summary>
public class MonitoringService(
    AppDbContext db,
    SettingsService settingsService,
    AlertPublisher alerts,
    ProtectionService protection,
    CommandService commands)
{
    /// <summary>Скільки секунд після початку чи кінця запуску ще вважається «вчасно».</summary>
    private const int ScheduleWindowSeconds = 120;

    public async Task<MonitoringResult> RunAsync()
    {
        var now = DateTimeOffset.UtcNow;
        var expired = await db.Commands
            .Where(item => item.Status == CommandStatus.Queued && item.ExpiresAt <= now)
            .ExecuteUpdateAsync(update => update
                .SetProperty(item => item.Status, CommandStatus.Expired)
                .SetProperty(item => item.CompletedAt, now));

        var newAlerts = 0;
        var stopped = 0;
        var circuits = await db.Circuits.Include(item => item.Controller).ToListAsync();
        foreach (var circuit in circuits)
        {
            var settings = await settingsService.ForCircuitAsync(circuit.Id);
            var seen = circuit.Controller?.LastSeenAt;
            if (seen < now.AddMinutes(-settings.OfflineAfterMinutes)
                && await alerts.RaiseAsync(circuit.Id, AlertType.ControllerOffline,
                    AlertSeverity.Warning, $"No data since {seen:u}."))
            {
                newAlerts++;
            }

            if (IsPumping(circuit.Mode)
                && circuit.ModeChangedAt < now.AddMinutes(-circuit.MaxRunMinutes))
            {
                await protection.QueueAsync(circuit, CircuitMode.Off, "Time limit.");
                if (await alerts.RaiseAsync(circuit.Id, AlertType.RunTimeExceeded,
                    AlertSeverity.Warning,
                    $"Run time exceeded {circuit.MaxRunMinutes} min."))
                {
                    newAlerts++;
                    stopped++;
                }
            }
        }

        var scheduled = await RunSchedulesAsync(now);
        await db.SaveChangesAsync();
        return new MonitoringResult(expired, newAlerts, stopped, await PurgeAsync(now), scheduled);
    }

    /// <summary>
    /// Запуск і зупинка за тижневим розкладом. Час запуску вважається локальним
    /// часом об'єкта. Команда створюється один раз: повторний прохід моніторингу
    /// у межах вікна бачить уже створену команду й нічого не додає.
    /// </summary>
    private async Task<int> RunSchedulesAsync(DateTimeOffset now)
    {
        var created = 0;
        var schedules = await db.Schedules
            .Include(item => item.Circuit).ThenInclude(item => item!.WaterObject)
            .Include(item => item.Circuit).ThenInclude(item => item!.Controller)
            .Where(item => item.IsEnabled && item.Circuit!.Controller != null)
            .ToListAsync();

        foreach (var schedule in schedules)
        {
            var circuit = schedule.Circuit!;
            var zone = FindZone(circuit.WaterObject!.TimeZone);
            var localToday = TimeZoneInfo.ConvertTime(now, zone).Date;
            // Запуск міг початися ввечері вчора, тому перевіряємо обидві дати.
            foreach (var day in new[] { localToday, localToday.AddDays(-1) })
            {
                if (day.DayOfWeek != schedule.DayOfWeek)
                {
                    continue;
                }

                var local = DateTime.SpecifyKind(day + schedule.StartTime.ToTimeSpan(), DateTimeKind.Unspecified);
                // Npgsql приймає лише час зі зсувом UTC.
                var start = new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUniversalTime();
                var end = start.AddMinutes(schedule.DurationMinutes);

                if (InWindow(now, start) && await NotYetCreatedAsync(circuit.Id, schedule.Mode, start))
                {
                    await commands.CreateScheduledAsync(circuit, schedule.Mode);
                    created++;
                }
                else if (InWindow(now, end) && circuit.Mode == schedule.Mode
                    && await NotYetCreatedAsync(circuit.Id, CircuitMode.Off, end))
                {
                    await commands.CreateScheduledAsync(circuit, CircuitMode.Off);
                    created++;
                }
            }
        }

        return created;
    }

    private static bool InWindow(DateTimeOffset now, DateTimeOffset moment) =>
        now >= moment && now < moment.AddSeconds(ScheduleWindowSeconds);

    private async Task<bool> NotYetCreatedAsync(Guid circuitId, CircuitMode mode, DateTimeOffset since) =>
        !(await db.Commands.AnyAsync(item => item.CircuitId == circuitId && item.Mode == mode
            && item.RequestedByUserId == null && item.CreatedAt >= since)
          || db.Commands.Local.Any(item => item.CircuitId == circuitId && item.Mode == mode
            && item.RequestedByUserId == null && item.CreatedAt >= since));

    private static TimeZoneInfo FindZone(string id)
    {
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(id);
        }
        catch (TimeZoneNotFoundException)
        {
            return TimeZoneInfo.Utc;
        }
    }

    /// <summary>Вилучає сирі покази, старші за строк зберігання організації.</summary>
    private async Task<int> PurgeAsync(DateTimeOffset now)
    {
        var total = 0;
        var organizations = await db.Organizations.Select(item => item.Id).ToListAsync();
        foreach (var id in organizations)
        {
            var settings = await settingsService.GetAsync(id);
            var limit = now.AddDays(-settings.TelemetryRetentionDays);
            total += await db.TelemetryReadings
                .Where(item => item.RecordedAt < limit
                    && item.Controller!.Circuit!.WaterObject!.OrganizationId == id)
                .ExecuteDeleteAsync();
        }

        return total;
    }

    private static bool IsPumping(CircuitMode mode) =>
        mode is CircuitMode.Circulation or CircuitMode.Fountain;
}

/// <summary>Фоновий запуск моніторингу з інтервалом із конфігурації.</summary>
public class MonitoringWorker(
    IServiceScopeFactory scopes,
    IConfiguration configuration,
    ILogger<MonitoringWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        var seconds = configuration.GetValue("Monitoring:IntervalSeconds", 30);
        if (seconds <= 0)
        {
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(seconds));
        while (await timer.WaitForNextTickAsync(stopping))
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<MonitoringService>()
                    .RunAsync();
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // Збій одного проходу не повинен зупиняти моніторинг.
                logger.LogError(exception, "Monitoring iteration failed");
            }
        }
    }
}
