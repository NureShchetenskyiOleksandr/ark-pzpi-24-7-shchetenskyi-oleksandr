using AquaContour.Api.Contracts;
using AquaContour.Api.Data;
using AquaContour.Api.Domain;
using AquaContour.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace AquaContour.Api.Services;

/// <summary>Сервісні завдання та акти виконаних робіт.</summary>
public class MaintenanceService(
    AppDbContext db,
    CurrentUser currentUser,
    WaterObjectService waterObjects,
    AuditTrail audit)
{
    public async Task<List<ServiceTaskResponse>> ListAsync(ServiceTaskStatus? status)
    {
        var query = Owned().AsNoTracking();
        if (status is not null)
        {
            query = query.Where(task => task.Status == status);
        }

        var tasks = await query.OrderBy(task => task.DueDate).ToListAsync();
        return tasks.ConvertAll(ToResponse);
    }

    public async Task<ServiceTaskResponse> GetAsync(Guid id) =>
        ToResponse(await FindAsync(id));

    public async Task<ServiceTaskResponse> CreateAsync(ServiceTaskRequest request)
    {
        var task = new ServiceTask { Id = Guid.NewGuid(), Title = request.Title };
        await ApplyAsync(task, request);
        db.ServiceTasks.Add(task);
        audit.Add("Create", nameof(ServiceTask), task.Id);
        await db.SaveChangesAsync();
        return ToResponse(task);
    }

    public async Task<ServiceTaskResponse> UpdateAsync(Guid id, ServiceTaskRequest request)
    {
        var task = await FindAsync(id);
        await ApplyAsync(task, request);
        audit.Add("Update", nameof(ServiceTask), id);
        await db.SaveChangesAsync();
        return ToResponse(task);
    }

    public async Task DeleteAsync(Guid id)
    {
        db.ServiceTasks.Remove(await FindAsync(id));
        audit.Add("Delete", nameof(ServiceTask), id);
        await db.SaveChangesAsync();
    }

    public async Task<ServiceReportResponse> GetReportAsync(Guid taskId)
    {
        var report = (await FindAsync(taskId)).Report
            ?? throw ApiException.NotFound(nameof(ServiceReport));
        return ToResponse(report);
    }

    /// <summary>
    /// Приймає акт, створений застосунком. Повторне надсилання з тим самим
    /// ClientRequestId повертає вже збережений акт (ідемпотентність).
    /// </summary>
    public async Task<(ServiceReportResponse Report, bool IsNew)> SubmitReportAsync(
        Guid taskId, ServiceReportRequest request)
    {
        var task = await FindAsync(taskId);
        if (task.Report is not null)
        {
            return task.Report.ClientRequestId == request.ClientRequestId
                ? (ToResponse(task.Report), false)
                : throw ApiException.Conflict("Task already has a report.");
        }

        var report = CreateReport(taskId, request);
        db.ServiceReports.Add(report);
        task.Status = ServiceTaskStatus.Done;
        audit.Add("Create", nameof(ServiceReport), report.Id);
        await db.SaveChangesAsync();
        return (ToResponse(report), true);
    }

    private const int MaxPhotoBytes = 3 * 1024 * 1024;
    private const int MaxPhotosPerTask = 12;
    private static readonly string[] PhotoTypes = ["image/jpeg", "image/png"];

    /// <summary>
    /// Зберігає фотографію до завдання. Повторне надсилання з тим самим
    /// ClientPhotoId повертає вже збережену (ідемпотентність, як і для актів).
    /// </summary>
    public async Task<(PhotoResponse Photo, bool IsNew)> AddPhotoAsync(
        Guid taskId, PhotoUploadRequest request)
    {
        await FindAsync(taskId);
        var existing = await db.ServicePhotos.AsNoTracking().SingleOrDefaultAsync(
            item => item.ServiceTaskId == taskId && item.ClientPhotoId == request.ClientPhotoId);
        if (existing is not null)
        {
            return (ToResponse(existing), false);
        }

        if (!PhotoTypes.Contains(request.ContentType))
        {
            throw ApiException.BadRequest("Only JPEG and PNG photos are accepted.");
        }

        byte[] data;
        try
        {
            data = Convert.FromBase64String(request.DataBase64);
        }
        catch (FormatException)
        {
            throw ApiException.BadRequest("Photo must be Base64.");
        }

        if (data.Length is 0 or > MaxPhotoBytes || !LooksLikeImage(data, request.ContentType))
        {
            throw ApiException.BadRequest("Photo must be a JPEG or PNG image up to 3 MiB.");
        }

        if (await db.ServicePhotos.CountAsync(item => item.ServiceTaskId == taskId) >= MaxPhotosPerTask)
        {
            throw ApiException.Conflict("Too many photos for this task.");
        }

        var photo = new ServicePhoto
        {
            Id = Guid.NewGuid(),
            ServiceTaskId = taskId,
            AuthorId = currentUser.Id,
            ClientPhotoId = request.ClientPhotoId,
            ContentType = request.ContentType,
            SizeBytes = data.Length,
            TakenAt = request.TakenAt.ToUniversalTime(),
            Data = data
        };
        db.ServicePhotos.Add(photo);
        audit.Add("Create", nameof(ServicePhoto), photo.Id);
        await db.SaveChangesAsync();
        return (ToResponse(photo), true);
    }

    public async Task<List<PhotoResponse>> ListPhotosAsync(Guid taskId)
    {
        await FindAsync(taskId);
        var items = await db.ServicePhotos.AsNoTracking()
            .Where(item => item.ServiceTaskId == taskId)
            .OrderBy(item => item.TakenAt).ToListAsync();
        return items.ConvertAll(ToResponse);
    }

    public async Task<ServicePhoto> GetPhotoAsync(Guid photoId) =>
        await db.ServicePhotos.AsNoTracking().SingleOrDefaultAsync(item => item.Id == photoId
            && item.ServiceTask!.WaterObject!.OrganizationId == currentUser.OrganizationId)
        ?? throw ApiException.NotFound(nameof(ServicePhoto));

    /// <summary>Перевіряє підпис файла, щоб під виглядом фото не зберігався довільний вміст.</summary>
    private static bool LooksLikeImage(byte[] data, string contentType) => contentType == "image/png"
        ? data.Length > 8 && data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47
        : data.Length > 3 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF;

    private static PhotoResponse ToResponse(ServicePhoto photo) => new(
        photo.Id, photo.ServiceTaskId, photo.ClientPhotoId, photo.ContentType, photo.SizeBytes,
        photo.TakenAt);

    private ServiceReport CreateReport(Guid taskId, ServiceReportRequest request) => new()
    {
        Id = Guid.NewGuid(),
        ServiceTaskId = taskId,
        AuthorId = currentUser.Id,
        ClientRequestId = request.ClientRequestId,
        Notes = request.Notes ?? string.Empty,
        PerformedAt = request.PerformedAt.ToUniversalTime(),
        Checklist = request.Checklist
            .ConvertAll(item => new ChecklistEntry { Item = item.Item, IsDone = item.IsDone }),
        Measurements = request.Measurements.ConvertAll(item => new Measurement
        {
            Parameter = item.Parameter,
            Value = item.Value,
            Unit = item.Unit
        })
    };

    private IQueryable<ServiceTask> Owned() => db.ServiceTasks.Where(task =>
        task.WaterObject!.OrganizationId == currentUser.OrganizationId);

    private async Task<ServiceTask> FindAsync(Guid id) =>
        await Owned()
            .Include(task => task.Report!.Checklist)
            .Include(task => task.Report!.Measurements)
            .AsSplitQuery()
            .SingleOrDefaultAsync(task => task.Id == id)
        ?? throw ApiException.NotFound(nameof(ServiceTask));

    /// <summary>Перевіряє, що об'єкт і виконавець належать організації.</summary>
    private async Task ApplyAsync(ServiceTask task, ServiceTaskRequest request)
    {
        await waterObjects.FindAsync(request.WaterObjectId);
        var isForeignAssignee = request.AssigneeId is not null && !await db.Users.AnyAsync(
            user => user.Id == request.AssigneeId && user.IsActive
                && user.OrganizationId == currentUser.OrganizationId);
        if (isForeignAssignee)
        {
            throw ApiException.BadRequest("Unknown assignee.");
        }

        task.WaterObjectId = request.WaterObjectId;
        task.Title = request.Title;
        task.DueDate = request.DueDate;
        task.AssigneeId = request.AssigneeId;
        task.Status = request.Status;
    }

    private static ServiceTaskResponse ToResponse(ServiceTask task) => new(
        task.Id, task.WaterObjectId, task.Title, task.Status, task.DueDate, task.AssigneeId);

    private static ServiceReportResponse ToResponse(ServiceReport report) => new(
        report.Id, report.ServiceTaskId, report.AuthorId, report.Notes, report.PerformedAt,
        report.Checklist.Select(item => new ChecklistItemDto(item.Item, item.IsDone)).ToList(),
        report.Measurements
            .Select(item => new MeasurementDto(item.Parameter, item.Value, item.Unit))
            .ToList());
}
