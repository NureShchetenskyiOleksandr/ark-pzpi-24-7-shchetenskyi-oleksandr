using AquaContour.Api.Contracts;
using AquaContour.Api.Data;
using AquaContour.Api.Domain;
using AquaContour.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace AquaContour.Api.Services;

/// <summary>CRUD контурів і прив'язування контролерів.</summary>
public class CircuitService(
    AppDbContext db,
    CurrentUser currentUser,
    WaterObjectService waterObjects,
    AuditTrail audit)
{
    public async Task<List<CircuitResponse>> ListAsync(Guid waterObjectId)
    {
        await waterObjects.FindAsync(waterObjectId);
        var circuits = await Owned().AsNoTracking()
            .Where(circuit => circuit.WaterObjectId == waterObjectId)
            .OrderBy(circuit => circuit.Name)
            .ToListAsync();
        return circuits.ConvertAll(ToResponse);
    }

    public async Task<CircuitResponse> GetAsync(Guid id) => ToResponse(await FindAsync(id));

    public async Task<CircuitResponse> CreateAsync(Guid waterObjectId, CircuitRequest request)
    {
        await waterObjects.FindAsync(waterObjectId);
        var circuit = new Circuit
        {
            Id = Guid.NewGuid(),
            WaterObjectId = waterObjectId,
            Name = request.Name
        };
        Apply(circuit, request);

        db.Circuits.Add(circuit);
        audit.Add("Create", nameof(Circuit), circuit.Id);
        await db.SaveChangesAsync();
        return ToResponse(circuit);
    }

    public async Task<CircuitResponse> UpdateAsync(Guid id, CircuitRequest request)
    {
        var circuit = await FindAsync(id);
        Apply(circuit, request);
        audit.Add("Update", nameof(Circuit), id);
        await db.SaveChangesAsync();
        return ToResponse(circuit);
    }

    public async Task DeleteAsync(Guid id)
    {
        db.Circuits.Remove(await FindAsync(id));
        audit.Add("Delete", nameof(Circuit), id);
        await db.SaveChangesAsync();
    }

    public async Task<ControllerResponse> AttachControllerAsync(
        Guid circuitId, ControllerRequest request)
    {
        var circuit = await FindAsync(circuitId);
        if (circuit.Controller is not null)
        {
            throw ApiException.Conflict("Circuit already has a controller.");
        }

        var key = DeviceKey.Generate();
        var controller = new Controller
        {
            Id = Guid.NewGuid(),
            CircuitId = circuitId,
            SerialNumber = request.SerialNumber,
            ApiKeyHash = DeviceKey.Hash(key)
        };
        db.Controllers.Add(controller);
        audit.Add("Attach", nameof(Controller), controller.Id);
        await db.SaveChangesAsync();
        return new ControllerResponse(controller.Id, controller.SerialNumber, key);
    }

    /// <summary>Замінює ключ пристрою; старий одразу перестає діяти.</summary>
    public async Task<ControllerResponse> RotateKeyAsync(Guid circuitId)
    {
        var controller = (await FindAsync(circuitId)).Controller
            ?? throw ApiException.NotFound(nameof(Controller));
        var key = DeviceKey.Generate();
        controller.ApiKeyHash = DeviceKey.Hash(key);
        audit.Add("RotateKey", nameof(Controller), controller.Id);
        await db.SaveChangesAsync();
        return new ControllerResponse(controller.Id, controller.SerialNumber, key);
    }

    /// <summary>Відкликає ключ пристрою разом із прив'язкою та його архівом.</summary>
    public async Task DetachControllerAsync(Guid circuitId)
    {
        var controller = (await FindAsync(circuitId)).Controller
            ?? throw ApiException.NotFound(nameof(Controller));
        db.Controllers.Remove(controller);
        audit.Add("Detach", nameof(Controller), controller.Id);
        await db.SaveChangesAsync();
    }

    public async Task<Circuit> FindAsync(Guid id) =>
        await Owned().SingleOrDefaultAsync(circuit => circuit.Id == id)
        ?? throw ApiException.NotFound(nameof(Circuit));

    private IQueryable<Circuit> Owned() =>
        db.Circuits.Include(circuit => circuit.Controller).Where(circuit =>
            circuit.WaterObject!.OrganizationId == currentUser.OrganizationId);

    private static void Apply(Circuit circuit, CircuitRequest request)
    {
        circuit.Name = request.Name;
        circuit.MinWaterLevelCm = request.MinWaterLevelCm;
        circuit.MinFlowLpm = request.MinFlowLpm;
        circuit.MaxRunMinutes = request.MaxRunMinutes;
    }

    private static CircuitResponse ToResponse(Circuit circuit) => new(
        circuit.Id, circuit.WaterObjectId, circuit.Name, circuit.Mode,
        circuit.MinWaterLevelCm, circuit.MinFlowLpm, circuit.MaxRunMinutes,
        circuit.Controller?.SerialNumber, circuit.Controller?.FirmwareVersion);
}
