using System.Diagnostics;
using AquaContour.Api.Contracts;
using AquaContour.Api.Data;
using AquaContour.Api.Domain;
using AquaContour.Api.Infrastructure;
using AquaContour.Api.Services;
using AquaContour.Api.Services.Reports;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace AquaContour.Api.Controllers;

/// <summary>Сповіщення про відхилення.</summary>
[ApiController, Route("api/v1/alerts"), Authorize]
public class AlertsController(AlertService alerts, DraftService drafts) : ControllerBase
{
    [HttpGet]
    public Task<List<AlertResponse>> List(AlertStatus? status) => alerts.ListAsync(status);

    [HttpPost("{id:guid}/acknowledge"), Authorize(Roles = Roles.Staff)]
    public Task<AlertResponse> Acknowledge(Guid id) => alerts.AcknowledgeAsync(id);

    [HttpPost("{id:guid}/resolve"), Authorize(Roles = Roles.Staff)]
    public Task<AlertResponse> Resolve(Guid id) => alerts.ResolveAsync(id);

    [HttpPost("{id:guid}/service-task"), Authorize(Roles = Roles.Managers)]
    public async Task<ActionResult<ServiceTaskResponse>> CreateTask(
        Guid id, AlertTaskRequest request) =>
        StatusCode(201, await alerts.CreateTaskAsync(id, request.AssigneeId));

    [HttpPost("{id:guid}/explanation"), Authorize(Roles = Roles.Staff)]
    public async Task<ActionResult<DraftResponse>> Explain(
        Guid id, CancellationToken cancellation) =>
        StatusCode(201, await drafts.ExplainAlertAsync(id, cancellation));
}

/// <summary>Показники роботи контуру, калібрування, заміна ключа.</summary>
[ApiController, Route("api/v1/circuits/{id:guid}"), Authorize]
public class AnalyticsController(AnalyticsService analytics, CircuitService circuits)
    : ControllerBase
{
    [HttpGet("analytics")]
    public Task<AnalyticsResponse> Get(
        Guid id, DateTimeOffset? from, DateTimeOffset? to) =>
        analytics.GetAsync(id, from, to);

    [HttpGet("analytics/hourly")]
    public Task<List<HourlyAggregate>> Hourly(
        Guid id, DateTimeOffset? from, DateTimeOffset? to) =>
        analytics.GetHourlyAsync(id, from, to);

    [HttpPost("calibration"), Authorize(Roles = Roles.Staff)]
    public Task<CalibrationResponse> Calibrate(Guid id) => analytics.CalibrateAsync(id);

    [HttpPost("controller/key"), Authorize(Roles = Roles.Admin)]
    public Task<ControllerResponse> RotateKey(Guid id) => circuits.RotateKeyAsync(id);
}

/// <summary>Чернетки звітів і пояснень.</summary>
[ApiController, Route("api/v1"), Authorize]
public class DraftsController(DraftService drafts) : ControllerBase
{
    [HttpPost("service-tasks/{id:guid}/drafts"), Authorize(Roles = Roles.Staff)]
    public async Task<ActionResult<DraftResponse>> Create(
        Guid id, CancellationToken cancellation) =>
        StatusCode(201, await drafts.ForTaskAsync(id, cancellation));

    [HttpGet("drafts")]
    public Task<List<DraftResponse>> List() => drafts.ListAsync();

    [HttpPost("drafts/{id:guid}/review"), Authorize(Roles = Roles.Managers)]
    public Task<DraftResponse> Review(Guid id, DraftReviewRequest request) =>
        drafts.ReviewAsync(id, request);
}

/// <summary>Інструкції з обслуговування об'єкта.</summary>
[ApiController, Route("api/v1/objects/{id:guid}/instructions"), Authorize]
public class InstructionsController(
    WaterObjectService objects, AppDbContext db, AuditTrail audit) : ControllerBase
{
    [HttpPut, Authorize(Roles = Roles.Managers)]
    public async Task<IActionResult> Set(Guid id, InstructionsRequest request)
    {
        var item = await objects.FindAsync(id);
        item.Instructions = request.Instructions;
        audit.Add("Instructions", nameof(WaterObject), id);
        await db.SaveChangesAsync();
        return NoContent();
    }
}

/// <summary>Адміністрування організації.</summary>
[ApiController, Route("api/v1/admin"), Authorize(Roles = Roles.Admin)]
public class AdminController(
    AccountService accounts,
    SettingsService settingsService,
    DataTransferService transfer,
    CurrentUser currentUser,
    AuditTrail audit,
    AppDbContext db) : ControllerBase
{
    [HttpPost("users/{id:guid}/block")]
    public Task<UserResponse> Block(Guid id) => accounts.SetBlockedAsync(id, true);

    [HttpPost("users/{id:guid}/unblock")]
    public Task<UserResponse> Unblock(Guid id) => accounts.SetBlockedAsync(id, false);

    [HttpPut("users/{id:guid}/password")]
    public async Task<IActionResult> ResetPassword(Guid id, PasswordResetRequest request)
    {
        await accounts.ResetPasswordAsync(id, request.Password);
        return NoContent();
    }

    [HttpGet("settings")]
    public async Task<SettingsDto> GetSettings() =>
        SettingsDto.From(await settingsService.GetAsync(currentUser.OrganizationId));

    [HttpPut("settings")]
    public async Task<SettingsDto> UpdateSettings(SettingsDto request)
    {
        var settings = await settingsService.GetAsync(currentUser.OrganizationId);
        request.ApplyTo(settings);
        if (db.Entry(settings).State == EntityState.Detached)
        {
            db.Settings.Add(settings);
        }

        audit.Add("Update", nameof(OrganizationSettings), currentUser.OrganizationId);
        await db.SaveChangesAsync();
        return SettingsDto.From(settings);
    }

    /// <summary>Журнал дій із відбором і посторінковим виведенням.</summary>
    [HttpGet("audit-log")]
    public async Task<AuditPage> Audit(Guid? userId, string? entity, DateTimeOffset? from,
        DateTimeOffset? to, int page = 1, int pageSize = 20)
    {
        page = Math.Max(page, 1);
        pageSize = Math.Clamp(pageSize, 1, 100);
        var query = db.AuditLog.Where(
            item => item.User!.OrganizationId == currentUser.OrganizationId);
        if (userId is not null) query = query.Where(item => item.UserId == userId);
        if (entity is not null) query = query.Where(item => item.EntityName == entity);
        if (from is not null)
        {
            var start = from.Value.ToUniversalTime();
            query = query.Where(item => item.CreatedAt >= start);
        }

        if (to is not null)
        {
            var end = to.Value.ToUniversalTime();
            query = query.Where(item => item.CreatedAt <= end);
        }

        var total = await query.CountAsync();
        var items = await query.OrderByDescending(item => item.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(item => new AuditResponse(item.Id, item.UserId, item.Action,
                item.EntityName, item.EntityId, item.CreatedAt))
            .ToListAsync();
        return new AuditPage(total, page, pageSize, items);
    }

    [HttpGet("export")]
    public Task<ExportDocument> Export() => transfer.ExportAsync();

    [HttpPost("import")]
    public Task<ImportResult> Import(ExportDocument document) =>
        transfer.ImportAsync(document);
}

/// <summary>Реєстр сертифікатів організації.</summary>
[ApiController, Route("api/v1/certificates"), Authorize(Roles = Roles.Admin)]
public class CertificatesController(CertificateService certificates) : ControllerBase
{
    [HttpGet]
    public Task<List<CertificateResponse>> List() => certificates.ListAsync();

    [HttpPost]
    public async Task<ActionResult<CertificateResponse>> Register(
        CertificateRequest request) =>
        StatusCode(201, await certificates.RegisterAsync(request));

    [HttpPost("{id:guid}/revoke")]
    public Task<CertificateResponse> Revoke(Guid id) => certificates.RevokeAsync(id);
}

/// <summary>Випуски мікропрограми IoT-клієнтів.</summary>
[ApiController, Route("api/v1/firmware"), Authorize(Roles = Roles.Admin)]
public class FirmwareController(FirmwareService firmware) : ControllerBase
{
    [HttpGet]
    public Task<List<FirmwareReleaseResponse>> List() => firmware.ListAsync();

    [HttpPost]
    public async Task<ActionResult<FirmwareReleaseResponse>> Upload(
        FirmwareUploadRequest request) =>
        StatusCode(201, await firmware.UploadAsync(request));

    [HttpPost("{id:guid}/withdraw")]
    public Task<FirmwareReleaseResponse> Withdraw(Guid id) => firmware.SetActiveAsync(id, false);

    [HttpPost("{id:guid}/activate")]
    public Task<FirmwareReleaseResponse> Activate(Guid id) => firmware.SetActiveAsync(id, true);
}

/// <summary>Моніторинг платформи; доступний лише її оператору.</summary>
[ApiController, Route("api/v1/system"), AllowAnonymous]
[ServiceFilter(typeof(SystemKeyFilter))]
public class SystemController(
    AppDbContext db,
    LogBuffer logs,
    MonitoringService monitoring,
    IConfiguration configuration) : ControllerBase
{
    [HttpGet("status")]
    public async Task<SystemStatusResponse> Status()
    {
        var size = (await db.Database
            .SqlQueryRaw<long>("SELECT pg_database_size(current_database()) AS \"Value\"")
            .ToListAsync()).Single();
        var online = DateTimeOffset.UtcNow.AddMinutes(-5);
        var uptime = DateTime.UtcNow
            - Process.GetCurrentProcess().StartTime.ToUniversalTime();
        var directory = configuration["System:BackupDirectory"];
        var backups = Directory.Exists(directory)
            ? Directory.GetFiles(directory, "*.dump").Select(Path.GetFileName)
                .OfType<string>().OrderDescending().ToList()
            : [];

        return new SystemStatusResponse(true, uptime.TotalHours, size,
            await db.Organizations.CountAsync(),
            await db.Users.CountAsync(user => user.IsActive && !user.IsBlocked),
            await db.Controllers.CountAsync(),
            await db.Controllers.CountAsync(item => item.LastSeenAt >= online),
            await db.Alerts.CountAsync(item => item.Status != AlertStatus.Resolved),
            backups);
    }

    /// <summary>Останні записи системного журналу.</summary>
    [HttpGet("logs")]
    public IEnumerable<LogRecord> Logs(
        LogLevel level = LogLevel.Information, int limit = 50) =>
        logs.Read(level, Math.Clamp(limit, 1, 500));

    [HttpPost("monitoring/run")]
    public Task<MonitoringResult> RunMonitoring() => monitoring.RunAsync();
}

/// <summary>Перевірка живості для засобів розгортання (Docker, балансувальники).</summary>
[ApiController, Route("health"), AllowAnonymous]
public class HealthController(AppDbContext db) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> Get() =>
        await db.Database.CanConnectAsync()
            ? Ok(new { status = "ok", database = "up" })
            : StatusCode(503, new { status = "degraded", database = "down" });
}
