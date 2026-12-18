using AquaContour.Api.Analytics;
using AquaContour.Api.Data;
using AquaContour.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace AquaContour.Api.Services;

/// <summary>Правила реагування на нові покази контуру.</summary>
public class TelemetryAnalyzer(
    AppDbContext db,
    SettingsService settingsService,
    AlertPublisher alerts,
    ProtectionService protection)
{
    private const int SampleLimit = 100;

    public async Task AnalyzeAsync(Controller controller)
    {
        var circuit = controller.Circuit!;
        var settings = await settingsService.ForCircuitAsync(circuit.Id);
        var samples = await LoadSamplesAsync(controller.Id);
        var freshLimit = DateTimeOffset.UtcNow.AddMinutes(-settings.OfflineAfterMinutes);
        // Дані з буфера за минулий період не повинні керувати обладнанням зараз.
        if (samples.Count == 0 || samples[^1].At < freshLimit)
        {
            return;
        }

        await alerts.ResolveAsync(circuit.Id, AlertType.ControllerOffline);
        await CheckLevelAsync(circuit, settings, samples);
        await CheckDryRunAsync(circuit, settings, samples);
        await CheckCurrentAsync(circuit, settings, samples);
        await ConfirmStartAsync(circuit, settings, samples);
        await db.SaveChangesAsync();
    }

    private async Task CheckLevelAsync(
        Circuit circuit, OrganizationSettings settings, IReadOnlyList<Sample> samples)
    {
        var levels = TelemetryMath.MedianFilter(
            samples.Select(item => item.LevelCm).ToList(), settings.FilterWindow);
        var level = levels[^1];

        if (TelemetryMath.MustStop(level, circuit.MinWaterLevelCm))
        {
            await alerts.RaiseAsync(circuit.Id, AlertType.LowWaterLevel,
                AlertSeverity.Critical,
                $"Water level {level:F1} cm is below {circuit.MinWaterLevelCm:F1} cm.");
            if (IsPumping(circuit.Mode))
            {
                await protection.QueueAsync(circuit, CircuitMode.Off, "Low water level.");
            }
        }
        else if (TelemetryMath.CanStart(
            level, circuit.MinWaterLevelCm, settings.LevelHysteresisCm))
        {
            await alerts.ResolveAsync(circuit.Id, AlertType.LowWaterLevel);
        }
    }

    private async Task CheckDryRunAsync(
        Circuit circuit, OrganizationSettings settings, IReadOnlyList<Sample> samples)
    {
        var duration = TelemetryMath.DryRunDuration(samples, circuit.MinFlowLpm);
        if (duration.TotalSeconds < settings.DryRunSeconds)
        {
            return;
        }

        await alerts.RaiseAsync(circuit.Id, AlertType.DryRun, AlertSeverity.Critical,
            $"Pump runs without flow for {duration.TotalSeconds:F0} s.");
        await protection.QueueAsync(circuit, CircuitMode.EmergencyStop, "Dry run.");
    }

    private async Task CheckCurrentAsync(
        Circuit circuit, OrganizationSettings settings, IReadOnlyList<Sample> samples)
    {
        var running = samples.TakeLast(settings.FilterWindow)
            .Where(item => item.CurrentA > TelemetryMath.PumpOnCurrentA)
            .Select(item => item.CurrentA)
            .ToList();
        if (circuit.BaselineCurrentA is not { } baseline || running.Count == 0)
        {
            return;
        }

        var current = TelemetryMath.Median(running);
        var deviation = TelemetryMath.CurrentDeviationPercent(current, baseline);
        if (deviation > settings.CurrentDeviationPercent)
        {
            await alerts.RaiseAsync(circuit.Id, AlertType.CurrentAnomaly,
                AlertSeverity.Warning,
                $"Pump current {current:F2} A deviates by {deviation:F0} %.");
        }
        else
        {
            await alerts.ResolveAsync(circuit.Id, AlertType.CurrentAnomaly);
        }
    }

    /// <summary>
    /// Команда запуску вважається виконаною, лише коли є струм і потік. Без
    /// підтвердження за час DryRunSeconds вона отримує стан Failed.
    /// </summary>
    private async Task ConfirmStartAsync(
        Circuit circuit, OrganizationSettings settings, IReadOnlyList<Sample> samples)
    {
        var command = await db.Commands
            .Where(item => item.CircuitId == circuit.Id
                && item.Status == CommandStatus.Completed
                && item.ConfirmedAt == null
                && (item.Mode == CircuitMode.Circulation
                    || item.Mode == CircuitMode.Fountain))
            .OrderByDescending(item => item.CompletedAt)
            .FirstOrDefaultAsync();
        if (command is null)
        {
            return;
        }

        var after = samples.Where(item => item.At >= command.CompletedAt).ToList();
        if (after.Any(item => item.CurrentA > TelemetryMath.PumpOnCurrentA
                && item.FlowLpm >= circuit.MinFlowLpm))
        {
            command.ConfirmedAt = DateTimeOffset.UtcNow;
            await alerts.ResolveAsync(circuit.Id, AlertType.CommandNotConfirmed);
        }
        else if (after.Count > 0
            && (after[^1].At - command.CompletedAt!.Value).TotalSeconds
                >= settings.DryRunSeconds)
        {
            command.Status = CommandStatus.Failed;
            command.FailureReason = "Start is not confirmed by sensors.";
            await alerts.RaiseAsync(circuit.Id, AlertType.CommandNotConfirmed,
                AlertSeverity.Warning, command.FailureReason);
        }
    }

    private static bool IsPumping(CircuitMode mode) =>
        mode is CircuitMode.Circulation or CircuitMode.Fountain;

    private async Task<List<Sample>> LoadSamplesAsync(Guid controllerId)
    {
        var samples = await db.TelemetryReadings
            .Where(item => item.ControllerId == controllerId)
            .OrderByDescending(item => item.RecordedAt)
            .Take(SampleLimit)
            .Select(item => new Sample(item.RecordedAt, item.WaterLevelCm,
                item.FlowLpm, item.PumpCurrentA))
            .ToListAsync();
        samples.Reverse();
        return samples;
    }
}
