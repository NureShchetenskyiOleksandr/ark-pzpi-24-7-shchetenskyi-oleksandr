using AquaContour.Api.Data;
using AquaContour.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace AquaContour.Api.Services;

/// <summary>Захисні команди сервера (доповнюють локальний захист контролера).</summary>
public class ProtectionService(AppDbContext db, SettingsService settingsService)
{
    public async Task QueueAsync(Circuit circuit, CircuitMode mode, string reason)
    {
        var alreadyQueued = db.Commands.Local.Any(item => item.CircuitId == circuit.Id
                && item.Mode == mode && item.Status == CommandStatus.Queued)
            || await db.Commands.AnyAsync(item => item.CircuitId == circuit.Id
                && item.Mode == mode && (item.Status == CommandStatus.Queued
                    || item.Status == CommandStatus.Accepted));
        if (alreadyQueued || circuit.Mode == CircuitMode.EmergencyStop)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        // Ще не видані команди запуску скасовуються захистом.
        var pending = await db.Commands
            .Where(item => item.CircuitId == circuit.Id
                && item.Status == CommandStatus.Queued
                && item.Mode != CircuitMode.Off)
            .ToListAsync();
        pending.ForEach(item =>
        {
            item.Status = CommandStatus.Rejected;
            item.CompletedAt = now;
            item.FailureReason = reason;
        });

        var settings = await settingsService.ForCircuitAsync(circuit.Id);
        db.Commands.Add(new Command
        {
            Id = Guid.NewGuid(),
            CircuitId = circuit.Id,
            Mode = mode,
            Status = CommandStatus.Queued,
            CreatedAt = now,
            ExpiresAt = now.AddSeconds(settings.CommandTtlSeconds)
        });
    }
}
