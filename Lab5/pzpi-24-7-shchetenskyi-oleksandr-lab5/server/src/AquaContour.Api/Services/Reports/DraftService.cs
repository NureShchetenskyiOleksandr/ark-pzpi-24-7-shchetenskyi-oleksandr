using AquaContour.Api.Contracts;
using AquaContour.Api.Data;
using AquaContour.Api.Domain;
using AquaContour.Api.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace AquaContour.Api.Services.Reports;

/// <summary>Підготовка та погодження чернеток.</summary>
public class DraftService(
    AppDbContext db,
    CurrentUser currentUser,
    SettingsService settingsService,
    AlertService alerts,
    IReportWriter languageModel,
    TemplateReportWriter template,
    AuditTrail audit,
    ILogger<DraftService> logger)
{
    public async Task<DraftResponse> ForTaskAsync(Guid taskId, CancellationToken cancel)
    {
        var task = await db.ServiceTasks
            .Include(item => item.WaterObject)
            .Include(item => item.Report!.Checklist)
            .Include(item => item.Report!.Measurements)
            .AsSplitQuery()
            .SingleOrDefaultAsync(item => item.Id == taskId
                && item.WaterObject!.OrganizationId == currentUser.OrganizationId, cancel)
            ?? throw ApiException.NotFound(nameof(ServiceTask));

        var since = DateTimeOffset.UtcNow.AddDays(-30);
        var events = await db.Alerts
            .Where(item => item.Circuit!.WaterObjectId == task.WaterObjectId
                && item.CreatedAt >= since)
            .OrderBy(item => item.CreatedAt)
            .Select(item => new { item.CreatedAt, item.Type, item.Message })
            .Take(50)
            .ToListAsync(cancel);

        var report = task.Report;
        var language = await LanguageAsync(cancel);
        var (done, notDone) = language == "en"
            ? ("done", "not done")
            : ("виконано", "не виконано");
        var facts = new ReportFacts(
            task.Title,
            task.WaterObject!.Type.ToString(),
            task.WaterObject.Instructions,
            events.ConvertAll(item => $"{item.CreatedAt:u} {item.Type}: {item.Message}"),
            report?.Checklist.Select(item =>
                $"{item.Item}: {(item.IsDone ? done : notDone)}").ToList() ?? [],
            report?.Measurements.Select(item =>
                $"{item.Parameter} = {item.Value} {item.Unit}").ToList() ?? [],
            report?.Notes ?? string.Empty,
            language);
        return await SaveAsync(facts, taskId, null, cancel);
    }

    /// <summary>Пояснення події за журналом команд і показами навколо неї.</summary>
    public async Task<DraftResponse> ExplainAlertAsync(Guid alertId, CancellationToken cancel)
    {
        var alert = await alerts.FindAsync(alertId);
        var circuit = alert.Circuit!;
        var waterObject = await db.WaterObjects.SingleAsync(
            item => item.Id == circuit.WaterObjectId, cancel);
        var from = alert.CreatedAt.AddMinutes(-10);
        var to = alert.CreatedAt.AddMinutes(1);

        var commands = await db.Commands
            .Where(item => item.CircuitId == circuit.Id
                && item.CreatedAt >= from && item.CreatedAt <= to)
            .OrderBy(item => item.CreatedAt)
            .ToListAsync(cancel);
        var readings = await db.TelemetryReadings
            .Where(item => item.Controller!.CircuitId == circuit.Id
                && item.RecordedAt >= from && item.RecordedAt <= to)
            .OrderByDescending(item => item.RecordedAt)
            .Take(10)
            .ToListAsync(cancel);

        var events = commands
            .Select(item => $"{item.CreatedAt:u} command {item.Mode}: {item.Status}")
            .Append($"{alert.CreatedAt:u} {alert.Type}: {alert.Message}")
            .ToList();
        var measurements = readings.OrderBy(item => item.RecordedAt)
            .Select(item => $"{item.RecordedAt:u} level {item.WaterLevelCm} cm, " +
                $"flow {item.FlowLpm} l/min, current {item.PumpCurrentA} A")
            .ToList();
        var facts = new ReportFacts($"{alert.Type}, {circuit.Name}",
            waterObject.Type.ToString(), waterObject.Instructions, events, [],
            measurements, string.Empty, await LanguageAsync(cancel));
        return await SaveAsync(facts, null, alertId, cancel);
    }

    public async Task<List<DraftResponse>> ListAsync()
    {
        var items = await Owned().AsNoTracking()
            .OrderByDescending(item => item.CreatedAt).Take(100).ToListAsync();
        return items.ConvertAll(ToResponse);
    }

    /// <summary>Людина виправляє текст і затверджує або відхиляє його.</summary>
    public async Task<DraftResponse> ReviewAsync(Guid id, DraftReviewRequest request)
    {
        var draft = await Owned().SingleOrDefaultAsync(item => item.Id == id)
            ?? throw ApiException.NotFound(nameof(ReportDraft));
        if (draft.Status != DraftStatus.Draft)
        {
            throw ApiException.Conflict("Draft is already reviewed.");
        }

        draft.Text = request.Text ?? draft.Text;
        draft.Status = request.Approve ? DraftStatus.Approved : DraftStatus.Rejected;
        draft.ReviewedAt = DateTimeOffset.UtcNow;
        draft.ReviewedByUserId = currentUser.Id;
        audit.Add(draft.Status.ToString(), nameof(ReportDraft), id);
        await db.SaveChangesAsync();
        return ToResponse(draft);
    }

    /// <summary>Модель - лише за дозволу; у разі збою діє шаблон.</summary>
    private async Task<DraftResponse> SaveAsync(
        ReportFacts facts, Guid? taskId, Guid? alertId, CancellationToken cancel)
    {
        var settings = await settingsService.GetAsync(currentUser.OrganizationId);
        DraftText? result = null;
        if (settings.LanguageModelEnabled)
        {
            try
            {
                result = await languageModel.WriteAsync(facts, cancel);
            }
            catch (Exception exception) when (exception is not OperationCanceledException
                || !cancel.IsCancellationRequested)
            {
                logger.LogWarning(exception, "Language model is unavailable");
            }
        }

        if (result is not null && !DraftGuard.IsAllowed(result.Text))
        {
            logger.LogWarning("Model text rejected: chemical dosing advice");
            result = null;
        }

        result ??= template.Write(facts);
        var draft = new ReportDraft
        {
            Id = Guid.NewGuid(),
            OrganizationId = currentUser.OrganizationId,
            ServiceTaskId = taskId,
            AlertId = alertId,
            Text = result.Text.Length > 8000 ? result.Text[..8000] : result.Text,
            Generator = result.Generator,
            Status = DraftStatus.Draft,
            CreatedAt = DateTimeOffset.UtcNow
        };
        db.ReportDrafts.Add(draft);
        audit.Add("Create", nameof(ReportDraft), draft.Id);
        await db.SaveChangesAsync(cancel);
        return ToResponse(draft);
    }

    private Task<string> LanguageAsync(CancellationToken cancel) => db.Users
        .Where(user => user.Id == currentUser.Id)
        .Select(user => user.Language)
        .SingleAsync(cancel);

    private IQueryable<ReportDraft> Owned() => db.ReportDrafts.Where(
        item => item.OrganizationId == currentUser.OrganizationId);

    private static DraftResponse ToResponse(ReportDraft item) => new(
        item.Id, item.ServiceTaskId, item.AlertId, item.Text, item.Generator,
        item.Status, item.CreatedAt, item.ReviewedAt);
}
