using AquaContour.Api.Contracts;
using AquaContour.Api.Data;
using AquaContour.Api.Domain;
using AquaContour.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace AquaContour.Api.Services;

/// <summary>Автоматичне створення та закриття сповіщень.</summary>
public class AlertPublisher(AppDbContext db, ILogger<AlertPublisher> logger)
{
    /// <summary>Створює сповіщення, якщо такого незакритого ще немає.</summary>
    public async Task<bool> RaiseAsync(
        Guid circuitId, AlertType type, AlertSeverity severity, string message)
    {
        if (await ActiveAsync(circuitId, type) is not null)
        {
            return false;
        }

        db.Alerts.Add(new Alert
        {
            Id = Guid.NewGuid(),
            CircuitId = circuitId,
            Type = type,
            Severity = severity,
            Status = AlertStatus.Open,
            Message = message,
            CreatedAt = DateTimeOffset.UtcNow
        });
        logger.LogWarning("Alert {Type} on circuit {Circuit}: {Message}",
            type, circuitId, message);
        return true;
    }

    /// <summary>Закриває сповіщення, коли причина зникла.</summary>
    public async Task ResolveAsync(Guid circuitId, AlertType type)
    {
        if (await ActiveAsync(circuitId, type) is { } alert)
        {
            alert.Status = AlertStatus.Resolved;
            alert.ResolvedAt = DateTimeOffset.UtcNow;
        }
    }

    private async Task<Alert?> ActiveAsync(Guid circuitId, AlertType type) =>
        // Спершу ще не збережені записи поточної одиниці роботи.
        db.Alerts.Local.FirstOrDefault(item => item.CircuitId == circuitId
            && item.Type == type && item.Status != AlertStatus.Resolved)
        ?? await db.Alerts.FirstOrDefaultAsync(item => item.CircuitId == circuitId
            && item.Type == type && item.Status != AlertStatus.Resolved);
}

/// <summary>Робота користувача зі сповіщеннями своєї організації.</summary>
public class AlertService(AppDbContext db, CurrentUser currentUser, AuditTrail audit)
{
    public async Task<List<AlertResponse>> ListAsync(AlertStatus? status)
    {
        var query = Owned().AsNoTracking();
        if (status is not null)
        {
            query = query.Where(item => item.Status == status);
        }

        var items = await query.OrderByDescending(item => item.CreatedAt)
            .Take(200).ToListAsync();
        return items.ConvertAll(ToResponse);
    }

    public async Task<AlertResponse> AcknowledgeAsync(Guid id)
    {
        var alert = await FindAsync(id);
        if (alert.Status != AlertStatus.Open)
        {
            throw ApiException.Conflict("Alert is not open.");
        }

        alert.Status = AlertStatus.Acknowledged;
        alert.AcknowledgedAt = DateTimeOffset.UtcNow;
        alert.AcknowledgedByUserId = currentUser.Id;
        audit.Add("Acknowledge", nameof(Alert), id);
        await db.SaveChangesAsync();
        return ToResponse(alert);
    }

    public async Task<AlertResponse> ResolveAsync(Guid id)
    {
        var alert = await FindAsync(id);
        if (alert.Status == AlertStatus.Resolved)
        {
            throw ApiException.Conflict("Alert is already resolved.");
        }

        alert.Status = AlertStatus.Resolved;
        alert.ResolvedAt = DateTimeOffset.UtcNow;
        audit.Add("Resolve", nameof(Alert), id);
        await db.SaveChangesAsync();
        return ToResponse(alert);
    }

    /// <summary>Крок бізнес-процесу: зі сповіщення створюється завдання.</summary>
    public async Task<ServiceTaskResponse> CreateTaskAsync(Guid id, Guid? assigneeId)
    {
        var alert = await FindAsync(id);
        if (alert.ServiceTaskId is not null)
        {
            throw ApiException.Conflict("Alert already has a service task.");
        }

        if (assigneeId is not null && !await db.Users.AnyAsync(user =>
                user.Id == assigneeId && user.IsActive
                && user.OrganizationId == currentUser.OrganizationId))
        {
            throw ApiException.BadRequest("Unknown assignee.");
        }

        var days = alert.Severity == AlertSeverity.Critical ? 0 : 3;
        var task = new ServiceTask
        {
            Id = Guid.NewGuid(),
            WaterObjectId = alert.Circuit!.WaterObjectId,
            Title = $"{alert.Type}: {alert.Circuit.Name}",
            DueDate = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(days)),
            AssigneeId = assigneeId,
            Status = ServiceTaskStatus.Planned
        };
        db.ServiceTasks.Add(task);
        alert.ServiceTaskId = task.Id;
        audit.Add("Create", nameof(ServiceTask), task.Id);
        await db.SaveChangesAsync();
        return new ServiceTaskResponse(task.Id, task.WaterObjectId, task.Title,
            task.Status, task.DueDate, task.AssigneeId);
    }

    public async Task<Alert> FindAsync(Guid id) =>
        await Owned().SingleOrDefaultAsync(item => item.Id == id)
        ?? throw ApiException.NotFound(nameof(Alert));

    private IQueryable<Alert> Owned() => db.Alerts.Include(item => item.Circuit)
        .Where(item => item.Circuit!.WaterObject!.OrganizationId
            == currentUser.OrganizationId);

    private static AlertResponse ToResponse(Alert item) => new(
        item.Id, item.CircuitId, item.Type, item.Severity, item.Status, item.Message,
        item.CreatedAt, item.AcknowledgedAt, item.ResolvedAt, item.ServiceTaskId);
}
