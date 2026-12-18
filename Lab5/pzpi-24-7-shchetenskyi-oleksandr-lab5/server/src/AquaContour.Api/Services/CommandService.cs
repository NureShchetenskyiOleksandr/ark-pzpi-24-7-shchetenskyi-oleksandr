using AquaContour.Api.Analytics;
using AquaContour.Api.Contracts;
using AquaContour.Api.Data;
using AquaContour.Api.Domain;
using AquaContour.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace AquaContour.Api.Services;

/// <summary>Черга команд керування та взаємні блокування режимів.</summary>
public class CommandService(
    AppDbContext db,
    CurrentUser currentUser,
    CircuitService circuits,
    SettingsService settingsService,
    AuditTrail audit)
{
    /// <summary>
    /// Створює команду. Відхилена блокуваннями команда також зберігається,
    /// щоб у журналі лишалася причина відмови.
    /// </summary>
    public async Task<CommandResponse> CreateAsync(Guid circuitId, CommandRequest request)
    {
        var circuit = await circuits.FindAsync(circuitId);
        await ExpireOverdueAsync(circuitId);
        var settings = await settingsService.GetAsync(currentUser.OrganizationId);
        var rejection = await FindRejectionReasonAsync(circuit, request.Mode, settings);
        var now = DateTimeOffset.UtcNow;

        var command = new Command
        {
            Id = Guid.NewGuid(),
            CircuitId = circuitId,
            RequestedByUserId = currentUser.Id,
            Mode = request.Mode,
            Status = rejection is null ? CommandStatus.Queued : CommandStatus.Rejected,
            CreatedAt = now,
            ExpiresAt = now.AddSeconds(settings.CommandTtlSeconds),
            CompletedAt = rejection is null ? null : now,
            FailureReason = rejection
        };
        db.Commands.Add(command);
        audit.Add("Create", nameof(Command), command.Id);
        await db.SaveChangesAsync();
        return ToResponse(command);
    }

    /// <summary>
    /// Команда за розкладом: ті самі блокування, що й для ручної команди,
    /// але без користувача-автора (як і захисні команди сервера).
    /// </summary>
    public async Task<Command> CreateScheduledAsync(Circuit circuit, CircuitMode mode)
    {
        var settings = await settingsService.ForCircuitAsync(circuit.Id);
        var rejection = await FindRejectionReasonAsync(circuit, mode, settings);
        var now = DateTimeOffset.UtcNow;
        var command = new Command
        {
            Id = Guid.NewGuid(),
            CircuitId = circuit.Id,
            Mode = mode,
            Status = rejection is null ? CommandStatus.Queued : CommandStatus.Rejected,
            CreatedAt = now,
            ExpiresAt = now.AddSeconds(settings.CommandTtlSeconds),
            CompletedAt = rejection is null ? null : now,
            FailureReason = rejection is null ? null : "Schedule: " + rejection
        };
        db.Commands.Add(command);
        return command;
    }

    public async Task<List<CommandResponse>> ListAsync(Guid circuitId)
    {
        await circuits.FindAsync(circuitId);
        await ExpireOverdueAsync(circuitId);
        var items = await db.Commands.AsNoTracking()
            .Where(command => command.CircuitId == circuitId)
            .OrderByDescending(command => command.CreatedAt)
            .Take(100)
            .ToListAsync();
        return items.ConvertAll(ToResponse);
    }

    /// <summary>Позначає прострочені команди, щоб вони не виконалися пізніше.</summary>
    public async Task ExpireOverdueAsync(Guid circuitId)
    {
        var now = DateTimeOffset.UtcNow;
        await db.Commands
            .Where(command => command.CircuitId == circuitId
                && command.Status == CommandStatus.Queued
                && command.ExpiresAt <= now)
            .ExecuteUpdateAsync(update => update
                .SetProperty(command => command.Status, CommandStatus.Expired)
                .SetProperty(command => command.CompletedAt, now));
    }

    private async Task<string?> FindRejectionReasonAsync(
        Circuit circuit, CircuitMode mode, OrganizationSettings settings)
    {
        if (circuit.Controller is null)
        {
            return "Circuit has no controller.";
        }

        //Вимкнення та аварійна зупинка дозволені завжди.
        if (mode is CircuitMode.Off or CircuitMode.EmergencyStop)
        {
            return null;
        }

        if (circuit.Mode == CircuitMode.EmergencyStop)
        {
            return "Emergency stop is active; switch the circuit off first.";
        }

        var hasActive = await db.Commands.AnyAsync(command =>
            command.CircuitId == circuit.Id
            && (command.Status == CommandStatus.Queued
                || command.Status == CommandStatus.Accepted));
        if (hasActive)
        {
            return "Another command is still being executed.";
        }

        var hasDryRun = await db.Alerts.AnyAsync(alert => alert.CircuitId == circuit.Id
            && alert.Type == AlertType.DryRun && alert.Status != AlertStatus.Resolved);
        if (hasDryRun)
        {
            return "Unresolved dry run alert; inspect the pump first.";
        }

        var levels = await db.TelemetryReadings
            .Where(item => item.ControllerId == circuit.Controller.Id)
            .OrderByDescending(item => item.RecordedAt)
            .Select(item => item.WaterLevelCm)
            .Take(settings.FilterWindow)
            .ToListAsync();
        var isLow = levels.Count > 0 && !TelemetryMath.CanStart(
            TelemetryMath.Median(levels), circuit.MinWaterLevelCm,
            settings.LevelHysteresisCm);
        return isLow ? "Water level is too low." : null;
    }

    public static CommandResponse ToResponse(Command command) => new(
        command.Id, command.CircuitId, command.Mode, command.Status, command.CreatedAt,
        command.ExpiresAt, command.CompletedAt, command.FailureReason);
}
