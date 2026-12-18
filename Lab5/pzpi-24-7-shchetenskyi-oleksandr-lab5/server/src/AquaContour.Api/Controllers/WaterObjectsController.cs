using AquaContour.Api.Contracts;
using AquaContour.Api.Infrastructure;
using AquaContour.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AquaContour.Api.Controllers;

/// <summary>Басейни та фонтани.</summary>
[ApiController, Route("api/v1/objects"), Authorize]
public class WaterObjectsController(
    WaterObjectService objects, CircuitService circuits) : ControllerBase
{
    [HttpGet]
    public Task<List<WaterObjectResponse>> List() => objects.ListAsync();

    [HttpGet("{id:guid}")]
    public Task<WaterObjectResponse> Get(Guid id) => objects.GetAsync(id);

    [HttpPost, Authorize(Roles = Roles.Managers)]
    public async Task<ActionResult<WaterObjectResponse>> Create(WaterObjectRequest request)
    {
        var item = await objects.CreateAsync(request);
        return CreatedAtAction(nameof(Get), new { id = item.Id }, item);
    }

    [HttpPut("{id:guid}"), Authorize(Roles = Roles.Managers)]
    public Task<WaterObjectResponse> Update(Guid id, WaterObjectRequest request) =>
        objects.UpdateAsync(id, request);

    [HttpDelete("{id:guid}"), Authorize(Roles = Roles.Admin)]
    public async Task<IActionResult> Delete(Guid id)
    {
        await objects.DeleteAsync(id);
        return NoContent();
    }

    [HttpGet("{id:guid}/statistics")]
    public Task<StatisticsResponse> Statistics(Guid id) => objects.GetStatisticsAsync(id);

    [HttpGet("{id:guid}/circuits")]
    public Task<List<CircuitResponse>> ListCircuits(Guid id) => circuits.ListAsync(id);

    [HttpPost("{id:guid}/circuits"), Authorize(Roles = Roles.Managers)]
    public async Task<ActionResult<CircuitResponse>> CreateCircuit(
        Guid id, CircuitRequest request) =>
        StatusCode(201, await circuits.CreateAsync(id, request));
}
