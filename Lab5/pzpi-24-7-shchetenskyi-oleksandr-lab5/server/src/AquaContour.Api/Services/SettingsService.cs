using AquaContour.Api.Data;
using AquaContour.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace AquaContour.Api.Services;

/// <summary>Параметри організації; до першої зміни діють типові значення.</summary>
public class SettingsService(AppDbContext db)
{
    public async Task<OrganizationSettings> GetAsync(Guid organizationId) =>
        await db.Settings.SingleOrDefaultAsync(
            item => item.OrganizationId == organizationId)
        ?? new OrganizationSettings { OrganizationId = organizationId };

    public async Task<OrganizationSettings> ForCircuitAsync(Guid circuitId) =>
        await GetAsync(await db.Circuits
            .Where(circuit => circuit.Id == circuitId)
            .Select(circuit => circuit.WaterObject!.OrganizationId)
            .SingleAsync());
}
