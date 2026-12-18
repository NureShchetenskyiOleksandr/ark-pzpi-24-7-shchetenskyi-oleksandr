using AquaContour.Api.Contracts;
using AquaContour.Api.Data;
using AquaContour.Api.Domain;
using AquaContour.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace AquaContour.Api.Services;

/// <summary>CRUD водних об'єктів і статистика за ними.</summary>
public class WaterObjectService(AppDbContext db, CurrentUser currentUser, AuditTrail audit)
{
    public async Task<List<WaterObjectResponse>> ListAsync() =>
        (await Owned().AsNoTracking().OrderBy(item => item.Name).ToListAsync())
        .ConvertAll(ToResponse);

    public async Task<WaterObjectResponse> GetAsync(Guid id) =>
        ToResponse(await FindAsync(id));

    public async Task<WaterObjectResponse> CreateAsync(WaterObjectRequest request)
    {
        var id = Guid.NewGuid();
        var item = new WaterObject
        {
            Id = id,
            OrganizationId = currentUser.OrganizationId,
            Name = request.Name,
            TimeZone = request.TimeZone,
            QrCode = $"AQC-{id:N}"
        };
        Apply(item, request);

        db.WaterObjects.Add(item);
        audit.Add("Create", nameof(WaterObject), id);
        await db.SaveChangesAsync();
        return ToResponse(item);
    }

    public async Task<WaterObjectResponse> UpdateAsync(Guid id, WaterObjectRequest request)
    {
        var item = await FindAsync(id);
        Apply(item, request);
        audit.Add("Update", nameof(WaterObject), id);
        await db.SaveChangesAsync();
        return ToResponse(item);
    }

    public async Task DeleteAsync(Guid id)
    {
        db.WaterObjects.Remove(await FindAsync(id));
        audit.Add("Delete", nameof(WaterObject), id);
        await db.SaveChangesAsync();
    }

    /// <summary>Агрегати обчислює СУБД, без завантаження архіву в пам'ять.</summary>
    public async Task<StatisticsResponse> GetStatisticsAsync(Guid id)
    {
        await FindAsync(id);
        var readings = db.TelemetryReadings.Where(
            item => item.Controller!.Circuit!.WaterObjectId == id);

        return new StatisticsResponse(
            await readings.CountAsync(),
            await readings.AverageAsync(item => (double?)item.TemperatureC),
            await readings.AverageAsync(item => (double?)item.FlowLpm),
            await readings.MinAsync(item => (double?)item.WaterLevelCm),
            await db.Commands.CountAsync(item => item.Circuit!.WaterObjectId == id
                && item.Status == CommandStatus.Completed),
            await db.ServiceTasks.CountAsync(item => item.WaterObjectId == id
                && item.Status == ServiceTaskStatus.Closed));
    }

    /// <summary>Знаходить об'єкт лише серед об'єктів власної організації.</summary>
    public async Task<WaterObject> FindAsync(Guid id) =>
        await Owned().SingleOrDefaultAsync(item => item.Id == id)
        ?? throw ApiException.NotFound(nameof(WaterObject));

    private IQueryable<WaterObject> Owned() =>
        db.WaterObjects.Where(item => item.OrganizationId == currentUser.OrganizationId);

    private static void Apply(WaterObject item, WaterObjectRequest request)
    {
        if (!TimeZoneInfo.TryFindSystemTimeZoneById(request.TimeZone, out _))
        {
            throw ApiException.BadRequest("Unknown time zone.");
        }

        item.Name = request.Name;
        item.Type = request.Type;
        item.Address = request.Address ?? string.Empty;
        item.TimeZone = request.TimeZone;
        item.UnitSystem = request.UnitSystem;
    }

    private static WaterObjectResponse ToResponse(WaterObject item) => new(
        item.Id, item.Name, item.Type, item.Address, item.TimeZone,
        item.UnitSystem, item.QrCode);
}
