using AquaContour.Api.Data;
using AquaContour.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace AquaContour.Api.Services;

/// <summary>Результат одного проходу фонового моніторингу.</summary>
public record MonitoringResult(
    int ExpiredCommands, int NewAlerts, int StoppedByTimeLimit, int PurgedReadings);

/// <summary>Періодичні перевірки, які не залежать від запитів клієнтів.</summary>
public class MonitoringService(
    AppDbContext db,
    SettingsService settingsService,
    AlertPublisher alerts,
    ProtectionService protection)
{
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

        await db.SaveChangesAsync();
        return new MonitoringResult(expired, newAlerts, stopped, await PurgeAsync(now));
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
