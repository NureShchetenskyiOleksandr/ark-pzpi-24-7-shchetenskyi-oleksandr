using AquaContour.Api.Contracts;
using AquaContour.Api.Data;
using AquaContour.Api.Domain;
using AquaContour.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace AquaContour.Api.Services;

/// <summary>Експорт та імпорт даних і налаштувань (без персональних даних).</summary>
public class DataTransferService(
    AppDbContext db,
    CurrentUser currentUser,
    SettingsService settingsService,
    AuditTrail audit)
{
    private const int FormatVersion = 1;

    public async Task<ExportDocument> ExportAsync()
    {
        var objects = await db.WaterObjects.AsNoTracking()
            .Where(item => item.OrganizationId == currentUser.OrganizationId)
            .Include(item => item.Circuits)
            .OrderBy(item => item.Name)
            .ToListAsync();
        var circuitIds = objects.SelectMany(item => item.Circuits)
            .Select(item => item.Id).ToList();
        var schedules = await db.Schedules.AsNoTracking()
            .Where(item => circuitIds.Contains(item.CircuitId))
            .ToListAsync();
        var settings = await settingsService.GetAsync(currentUser.OrganizationId);

        return new ExportDocument(FormatVersion, DateTimeOffset.UtcNow,
            SettingsDto.From(settings),
            objects.ConvertAll(item => new ExportObject(item.Name, item.Type,
                item.Address, item.TimeZone, item.UnitSystem, item.Instructions,
                item.Circuits.Select(circuit => new ExportCircuit(circuit.Name,
                    circuit.MinWaterLevelCm, circuit.MinFlowLpm, circuit.MaxRunMinutes,
                    schedules.Where(s => s.CircuitId == circuit.Id)
                        .Select(s => new ScheduleRequest(s.DayOfWeek, s.StartTime,
                            s.DurationMinutes, s.Mode, s.IsEnabled))
                        .ToList()))
                    .ToList())));
    }

    /// <summary>
    /// Додає об'єкти, назв яких ще немає, і замінює налаштування. Все
    /// зберігається одним SaveChanges: або повністю, або нічого.
    /// </summary>
    public async Task<ImportResult> ImportAsync(ExportDocument document)
    {
        if (document.FormatVersion != FormatVersion)
        {
            throw ApiException.BadRequest("Unsupported export format version.");
        }

        var organizationId = currentUser.OrganizationId;
        var known = await db.WaterObjects
            .Where(item => item.OrganizationId == organizationId)
            .Select(item => item.Name)
            .ToListAsync();
        var fresh = document.Objects
            .Where(item => !known.Contains(item.Name))
            .DistinctBy(item => item.Name)
            .ToList();

        foreach (var source in fresh)
        {
            AddObject(organizationId, source);
        }

        var settings = await settingsService.GetAsync(organizationId);
        document.Settings.ApplyTo(settings);
        if (db.Entry(settings).State == EntityState.Detached)
        {
            db.Settings.Add(settings);
        }

        audit.Add("Import", nameof(Organization), organizationId);
        await db.SaveChangesAsync();
        return new ImportResult(fresh.Count, document.Objects.Count - fresh.Count);
    }

    private void AddObject(Guid organizationId, ExportObject source)
    {
        var id = Guid.NewGuid();
        db.WaterObjects.Add(new WaterObject
        {
            Id = id,
            OrganizationId = organizationId,
            Name = source.Name,
            Type = source.Type,
            Address = source.Address,
            TimeZone = source.TimeZone,
            UnitSystem = source.UnitSystem,
            Instructions = source.Instructions,
            QrCode = $"AQC-{id:N}"
        });

        foreach (var item in source.Circuits)
        {
            var circuitId = Guid.NewGuid();
            db.Circuits.Add(new Circuit
            {
                Id = circuitId,
                WaterObjectId = id,
                Name = item.Name,
                MinWaterLevelCm = item.MinWaterLevelCm,
                MinFlowLpm = item.MinFlowLpm,
                MaxRunMinutes = item.MaxRunMinutes
            });
            db.Schedules.AddRange(item.Schedules.Select(s => new Schedule
            {
                Id = Guid.NewGuid(),
                CircuitId = circuitId,
                DayOfWeek = s.DayOfWeek,
                StartTime = s.StartTime,
                DurationMinutes = s.DurationMinutes,
                Mode = s.Mode,
                IsEnabled = s.IsEnabled
            }));
        }
    }
}
