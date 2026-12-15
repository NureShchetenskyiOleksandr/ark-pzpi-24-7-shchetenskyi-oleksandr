using AquaContour.Api.Analytics;
using AquaContour.Api.Contracts;
using AquaContour.Api.Data;
using AquaContour.Api.Domain;
using AquaContour.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace AquaContour.Api.Services;

/// <summary>Показники роботи контуру за період.</summary>
public class AnalyticsService(
    AppDbContext db,
    CurrentUser currentUser,
    CircuitService circuits,
    SettingsService settingsService,
    AuditTrail audit)
{
    private static readonly TimeSpan MaxGap = TimeSpan.FromMinutes(5);
    private const int SampleLimit = 20_000;

    public async Task<AnalyticsResponse> GetAsync(
        Guid circuitId, DateTimeOffset? from, DateTimeOffset? to)
    {
        var circuit = await circuits.FindAsync(circuitId);
        var settings = await settingsService.GetAsync(currentUser.OrganizationId);
        var (start, end) = Period(from, to);
        var samples = await LoadAsync(circuitId, start, end);

        var runtime = TelemetryMath.PumpRuntime(samples, MaxGap);
        var failures = await db.Alerts.CountAsync(alert => alert.CircuitId == circuitId
            && alert.CreatedAt >= start && alert.CreatedAt <= end
            && (alert.Type == AlertType.DryRun
                || alert.Type == AlertType.CommandNotConfirmed
                || alert.Type == AlertType.CurrentAnomaly));

        double? level = null;
        double? smoothedFlow = null;
        double? deviation = null;
        if (samples.Count > 0)
        {
            var window = settings.FilterWindow;
            level = TelemetryMath.MedianFilter(
                samples.Select(item => item.LevelCm).ToList(), window)[^1];
            smoothedFlow = TelemetryMath.MovingAverage(
                samples.Select(item => item.FlowLpm).ToList(), window)[^1];
            if (circuit.BaselineCurrentA is { } baseline
                && samples[^1].CurrentA > TelemetryMath.PumpOnCurrentA)
            {
                deviation = TelemetryMath.CurrentDeviationPercent(
                    samples[^1].CurrentA, baseline);
            }
        }

        return new AnalyticsResponse(samples.Count, level, smoothedFlow,
            circuit.BaselineCurrentA, deviation, runtime.TotalHours, failures,
            TelemetryMath.MtbfHours(runtime, failures));
    }

    /// <summary>Погодинні агрегати для графіків.</summary>
    public async Task<List<HourlyAggregate>> GetHourlyAsync(
        Guid circuitId, DateTimeOffset? from, DateTimeOffset? to)
    {
        await circuits.FindAsync(circuitId);
        var (start, end) = Period(from, to);
        var samples = await LoadAsync(circuitId, start, end);
        return samples
            .GroupBy(item => new DateTimeOffset(item.At.Year, item.At.Month,
                item.At.Day, item.At.Hour, 0, 0, TimeSpan.Zero))
            .Select(group => new HourlyAggregate(group.Key, group.Count(),
                group.Min(item => item.LevelCm), group.Average(item => item.FlowLpm),
                group.Max(item => item.CurrentA)))
            .ToList();
    }

    /// <summary>Iбаз - медіана струму за останніми показами справної роботи.</summary>
    public async Task<CalibrationResponse> CalibrateAsync(Guid circuitId)
    {
        var circuit = await circuits.FindAsync(circuitId);
        var currents = await db.TelemetryReadings
            .Where(item => item.Controller!.CircuitId == circuitId
                && item.PumpCurrentA > TelemetryMath.PumpOnCurrentA
                && item.FlowLpm >= circuit.MinFlowLpm)
            .OrderByDescending(item => item.RecordedAt)
            .Select(item => item.PumpCurrentA)
            .Take(20)
            .ToListAsync();
        if (currents.Count < 3)
        {
            throw ApiException.Conflict("At least 3 healthy pump readings are required.");
        }

        circuit.BaselineCurrentA = TelemetryMath.Median(currents);
        audit.Add("Calibrate", nameof(Circuit), circuitId);
        await db.SaveChangesAsync();
        return new CalibrationResponse(circuit.BaselineCurrentA.Value, currents.Count);
    }

    private static (DateTimeOffset, DateTimeOffset) Period(
        DateTimeOffset? from, DateTimeOffset? to) =>
        ((from ?? DateTimeOffset.UtcNow.AddDays(-1)).ToUniversalTime(),
            (to ?? DateTimeOffset.UtcNow).ToUniversalTime());

    private Task<List<Sample>> LoadAsync(
        Guid circuitId, DateTimeOffset start, DateTimeOffset end) =>
        db.TelemetryReadings
            .Where(item => item.Controller!.CircuitId == circuitId
                && item.RecordedAt >= start && item.RecordedAt <= end)
            .OrderBy(item => item.RecordedAt)
            .Take(SampleLimit)
            .Select(item => new Sample(item.RecordedAt, item.WaterLevelCm,
                item.FlowLpm, item.PumpCurrentA))
            .ToListAsync();
}
