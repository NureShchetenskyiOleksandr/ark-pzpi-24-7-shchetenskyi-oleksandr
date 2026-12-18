using AquaContour.Api.Contracts;
using AquaContour.Api.Data;
using AquaContour.Api.Infrastructure;
using AquaContour.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AquaContour.Api.Controllers;

/// <summary>Контури, їх контролери, розклади, команди та телеметрія.</summary>
[ApiController, Route("api/v1/circuits/{id:guid}"), Authorize]
public class CircuitsController(
    CircuitService circuits,
    ScheduleService schedules,
    CommandService commands,
    AppDbContext db) : ControllerBase
{
    [HttpGet]
    public Task<CircuitResponse> Get(Guid id) => circuits.GetAsync(id);

    [HttpPut, Authorize(Roles = Roles.Managers)]
    public Task<CircuitResponse> Update(Guid id, CircuitRequest request) =>
        circuits.UpdateAsync(id, request);

    [HttpDelete, Authorize(Roles = Roles.Admin)]
    public async Task<IActionResult> Delete(Guid id)
    {
        await circuits.DeleteAsync(id);
        return NoContent();
    }

    [HttpPut("controller"), Authorize(Roles = Roles.Admin)]
    public async Task<ActionResult<ControllerResponse>> Attach(
        Guid id, ControllerRequest request) =>
        StatusCode(201, await circuits.AttachControllerAsync(id, request));

    [HttpDelete("controller"), Authorize(Roles = Roles.Admin)]
    public async Task<IActionResult> Detach(Guid id)
    {
        await circuits.DetachControllerAsync(id);
        return NoContent();
    }

    [HttpGet("schedules")]
    public Task<List<ScheduleResponse>> ListSchedules(Guid id) => schedules.ListAsync(id);

    [HttpPost("schedules"), Authorize(Roles = Roles.Managers)]
    public async Task<ActionResult<ScheduleResponse>> CreateSchedule(
        Guid id, ScheduleRequest request) =>
        StatusCode(201, await schedules.CreateAsync(id, request));

    [HttpPut("schedules/{scheduleId:guid}"), Authorize(Roles = Roles.Managers)]
    public Task<ScheduleResponse> UpdateSchedule(
        Guid id, Guid scheduleId, ScheduleRequest request) =>
        schedules.UpdateAsync(id, scheduleId, request);

    [HttpDelete("schedules/{scheduleId:guid}"), Authorize(Roles = Roles.Managers)]
    public async Task<IActionResult> DeleteSchedule(Guid id, Guid scheduleId)
    {
        await schedules.DeleteAsync(id, scheduleId);
        return NoContent();
    }

    [HttpGet("commands")]
    public Task<List<CommandResponse>> ListCommands(Guid id) => commands.ListAsync(id);

    [HttpPost("commands"), Authorize(Roles = Roles.Staff)]
    public async Task<ActionResult<CommandResponse>> CreateCommand(
        Guid id, CommandRequest request) =>
        StatusCode(201, await commands.CreateAsync(id, request));

    /// <summary>Архів показів за період, не більше 1000 записів.</summary>
    [HttpGet("telemetry")]
    public async Task<List<ReadingResponse>> Telemetry(
        Guid id, DateTimeOffset? from, DateTimeOffset? to)
    {
        await circuits.FindAsync(id);
        var start = (from ?? DateTimeOffset.UtcNow.AddDays(-1)).ToUniversalTime();
        var end = (to ?? DateTimeOffset.UtcNow).ToUniversalTime();
        return await db.TelemetryReadings
            .Where(item => item.Controller!.CircuitId == id
                && item.RecordedAt >= start && item.RecordedAt <= end)
            .OrderByDescending(item => item.RecordedAt)
            .Take(1000)
            .Select(item => new ReadingResponse(item.RecordedAt, item.WaterLevelCm,
                item.TemperatureC, item.FlowLpm, item.PumpCurrentA))
            .ToListAsync();
    }
}
