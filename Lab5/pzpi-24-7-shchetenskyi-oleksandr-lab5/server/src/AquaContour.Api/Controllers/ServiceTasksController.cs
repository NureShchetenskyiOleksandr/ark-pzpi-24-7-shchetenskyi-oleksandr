using AquaContour.Api.Contracts;
using AquaContour.Api.Domain;
using AquaContour.Api.Infrastructure;
using AquaContour.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AquaContour.Api.Controllers;

/// <summary>План обслуговування та акти робіт.</summary>
[ApiController, Route("api/v1/service-tasks"), Authorize]
public class ServiceTasksController(MaintenanceService maintenance) : ControllerBase
{
    [HttpGet]
    public Task<List<ServiceTaskResponse>> List(ServiceTaskStatus? status) =>
        maintenance.ListAsync(status);

    [HttpGet("{id:guid}")]
    public Task<ServiceTaskResponse> Get(Guid id) => maintenance.GetAsync(id);

    [HttpPost, Authorize(Roles = Roles.Managers)]
    public async Task<ActionResult<ServiceTaskResponse>> Create(ServiceTaskRequest request)
    {
        var task = await maintenance.CreateAsync(request);
        return CreatedAtAction(nameof(Get), new { id = task.Id }, task);
    }

    [HttpPut("{id:guid}"), Authorize(Roles = Roles.Managers)]
    public Task<ServiceTaskResponse> Update(Guid id, ServiceTaskRequest request) =>
        maintenance.UpdateAsync(id, request);

    [HttpDelete("{id:guid}"), Authorize(Roles = Roles.Managers)]
    public async Task<IActionResult> Delete(Guid id)
    {
        await maintenance.DeleteAsync(id);
        return NoContent();
    }

    [HttpGet("{id:guid}/report")]
    public Task<ServiceReportResponse> GetReport(Guid id) => maintenance.GetReportAsync(id);

    [HttpPost("{id:guid}/report"), Authorize(Roles = Roles.Staff)]
    public async Task<ActionResult<ServiceReportResponse>> SubmitReport(
        Guid id, ServiceReportRequest request)
    {
        var (report, isNew) = await maintenance.SubmitReportAsync(id, request);
        return isNew ? StatusCode(201, report) : Ok(report);
    }

    [HttpGet("{id:guid}/photos")]
    public Task<List<PhotoResponse>> ListPhotos(Guid id) => maintenance.ListPhotosAsync(id);

    [HttpPost("{id:guid}/photos"), Authorize(Roles = Roles.Staff)]
    [RequestSizeLimit(6 * 1024 * 1024)]
    public async Task<ActionResult<PhotoResponse>> AddPhoto(Guid id, PhotoUploadRequest request)
    {
        var (photo, isNew) = await maintenance.AddPhotoAsync(id, request);
        return isNew ? StatusCode(201, photo) : Ok(photo);
    }
}

/// <summary>Файли фотографій сервісних завдань.</summary>
[ApiController, Route("api/v1/photos"), Authorize]
public class PhotosController(MaintenanceService maintenance) : ControllerBase
{
    [HttpGet("{id:guid}")]
    public async Task<FileContentResult> Get(Guid id)
    {
        var photo = await maintenance.GetPhotoAsync(id);
        return File(photo.Data, photo.ContentType);
    }
}
