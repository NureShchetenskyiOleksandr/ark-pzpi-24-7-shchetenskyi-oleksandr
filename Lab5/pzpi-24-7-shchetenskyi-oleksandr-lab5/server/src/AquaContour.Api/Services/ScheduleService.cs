using AquaContour.Api.Contracts;
using AquaContour.Api.Data;
using AquaContour.Api.Domain;
using AquaContour.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace AquaContour.Api.Services;

/// <summary>CRUD тижневого розкладу контуру.</summary>
public class ScheduleService(AppDbContext db, CircuitService circuits, AuditTrail audit)
{
    public async Task<List<ScheduleResponse>> ListAsync(Guid circuitId)
    {
        await circuits.FindAsync(circuitId);
        var items = await db.Schedules.AsNoTracking()
            .Where(item => item.CircuitId == circuitId)
            .ToListAsync();
        // Сортування в пам'яті: день тижня зберігається в БД рядком.
        return items.OrderBy(item => item.DayOfWeek).ThenBy(item => item.StartTime)
            .Select(ToResponse).ToList();
    }

    public async Task<ScheduleResponse> CreateAsync(Guid circuitId, ScheduleRequest request)
    {
        var circuit = await circuits.FindAsync(circuitId);
        var item = new Schedule { Id = Guid.NewGuid(), CircuitId = circuitId };
        Apply(item, request, circuit);
        await EnsureNoOverlapAsync(item);

        db.Schedules.Add(item);
        audit.Add("Create", nameof(Schedule), item.Id);
        await db.SaveChangesAsync();
        return ToResponse(item);
    }

    public async Task<ScheduleResponse> UpdateAsync(
        Guid circuitId, Guid id, ScheduleRequest request)
    {
        var circuit = await circuits.FindAsync(circuitId);
        var item = await FindAsync(circuitId, id);
        Apply(item, request, circuit);
        await EnsureNoOverlapAsync(item);
        audit.Add("Update", nameof(Schedule), id);
        await db.SaveChangesAsync();
        return ToResponse(item);
    }

    public async Task DeleteAsync(Guid circuitId, Guid id)
    {
        await circuits.FindAsync(circuitId);
        db.Schedules.Remove(await FindAsync(circuitId, id));
        audit.Add("Delete", nameof(Schedule), id);
        await db.SaveChangesAsync();
    }

    /// <summary>Два ввімкнені запуски одного дня не повинні перетинатися.</summary>
    private async Task EnsureNoOverlapAsync(Schedule item)
    {
        var sameDay = await db.Schedules.AsNoTracking()
            .Where(other => other.CircuitId == item.CircuitId && other.Id != item.Id
                && other.DayOfWeek == item.DayOfWeek && other.IsEnabled)
            .ToListAsync();
        var start = item.StartTime.ToTimeSpan().TotalMinutes;
        var overlaps = item.IsEnabled && sameDay.Any(other =>
        {
            var otherStart = other.StartTime.ToTimeSpan().TotalMinutes;
            return start < otherStart + other.DurationMinutes
                && otherStart < start + item.DurationMinutes;
        });
        if (overlaps)
        {
            throw ApiException.Conflict("Schedule overlaps another run.");
        }
    }

    private async Task<Schedule> FindAsync(Guid circuitId, Guid id) =>
        await db.Schedules.SingleOrDefaultAsync(
            item => item.Id == id && item.CircuitId == circuitId)
        ?? throw ApiException.NotFound(nameof(Schedule));

    private static void Apply(Schedule item, ScheduleRequest request, Circuit circuit)
    {
        if (request.DurationMinutes > circuit.MaxRunMinutes)
        {
            throw ApiException.BadRequest("Duration exceeds the circuit run limit.");
        }

        item.DayOfWeek = request.DayOfWeek;
        item.StartTime = request.StartTime;
        item.DurationMinutes = request.DurationMinutes;
        item.Mode = request.Mode;
        item.IsEnabled = request.IsEnabled;
    }

    private static ScheduleResponse ToResponse(Schedule item) => new(
        item.Id, item.DayOfWeek, item.StartTime, item.DurationMinutes,
        item.Mode, item.IsEnabled);
}
