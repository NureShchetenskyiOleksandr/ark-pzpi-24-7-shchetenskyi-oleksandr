using AquaContour.Api.Contracts;
using AquaContour.Api.Data;
using AquaContour.Api.Domain;
using AquaContour.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace AquaContour.Api.Services;

/// <summary>Взаємодія з IoT-контролером, який сам ініціює всі запити.</summary>
public class DeviceService(
    AppDbContext db, CommandService commands, TelemetryAnalyzer analyzer)
{
    /// <summary>Автентифікує пристрій за ключем і фіксує час його звернення.</summary>
    public async Task<Controller> AuthenticateAsync(string? key)
    {
        var hash = DeviceKey.Hash(key ?? string.Empty);
        var controller = await db.Controllers
            .Include(item => item.Circuit)
            .SingleOrDefaultAsync(item => item.ApiKeyHash == hash)
            ?? throw ApiException.Unauthorized("Unknown device key.");

        controller.LastSeenAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        return controller;
    }

    /// <summary>Видає команди з черги та переводить їх у стан «прийнята».</summary>
    public async Task<List<CommandResponse>> TakeCommandsAsync(Controller controller)
    {
        await commands.ExpireOverdueAsync(controller.CircuitId);
        var queued = await db.Commands
            .Where(command => command.CircuitId == controller.CircuitId
                && command.Status == CommandStatus.Queued)
            .OrderBy(command => command.CreatedAt)
            .ToListAsync();

        queued.ForEach(command => command.Status = CommandStatus.Accepted);
        await db.SaveChangesAsync();
        return queued.ConvertAll(CommandService.ToResponse);
    }

    public async Task<CommandResponse> CompleteCommandAsync(
        Controller controller, Guid commandId, CommandResultRequest result)
    {
        var command = await db.Commands.SingleOrDefaultAsync(item =>
            item.Id == commandId && item.CircuitId == controller.CircuitId)
            ?? throw ApiException.NotFound(nameof(Command));
        if (command.Status != CommandStatus.Accepted)
        {
            throw ApiException.Conflict("Command is not awaiting a result.");
        }

        command.Status = result.Succeeded ? CommandStatus.Completed : CommandStatus.Failed;
        command.CompletedAt = DateTimeOffset.UtcNow;
        command.FailureReason = result.Succeeded ? null : result.Reason;
        if (result.Succeeded)
        {
            controller.Circuit!.Mode = command.Mode;
            controller.Circuit.ModeChangedAt = command.CompletedAt;
        }

        await db.SaveChangesAsync();
        return CommandService.ToResponse(command);
    }

    /// <summary>
    /// Зберігає пакет показів. Повторно надіслані повідомлення відкидаються,
    /// тому контролер може безпечно повторювати передавання буфера.
    /// </summary>
    public async Task<TelemetryBatchResponse> SaveTelemetryAsync(
        Controller controller, TelemetryBatchRequest request)
    {
        var batch = request.Readings.DistinctBy(item => item.MessageId).ToList();
        var ids = batch.Select(item => item.MessageId).ToList();
        var known = await db.TelemetryReadings
            .Where(item => item.ControllerId == controller.Id && ids.Contains(item.MessageId))
            .Select(item => item.MessageId)
            .ToHashSetAsync();

        var fresh = batch.Where(item => !known.Contains(item.MessageId))
            .Select(item => new TelemetryReading
            {
                ControllerId = controller.Id,
                MessageId = item.MessageId,
                RecordedAt = item.RecordedAt.ToUniversalTime(),
                WaterLevelCm = item.WaterLevelCm,
                TemperatureC = item.TemperatureC,
                FlowLpm = item.FlowLpm,
                PumpCurrentA = item.PumpCurrentA
            })
            .ToList();
        db.TelemetryReadings.AddRange(fresh);
        await db.SaveChangesAsync();
        if (fresh.Count > 0)
        {
            await analyzer.AnalyzeAsync(controller);
        }

        return new TelemetryBatchResponse(fresh.Count, request.Readings.Count - fresh.Count);
    }
}
