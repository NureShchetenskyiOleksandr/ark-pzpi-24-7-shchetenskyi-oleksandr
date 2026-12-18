using System.ComponentModel.DataAnnotations;
using AquaContour.Api.Domain;

namespace AquaContour.Api.Contracts;

public record AlertResponse(
    Guid Id, Guid CircuitId, AlertType Type, AlertSeverity Severity, AlertStatus Status,
    string Message, DateTimeOffset CreatedAt, DateTimeOffset? AcknowledgedAt,
    DateTimeOffset? ResolvedAt, Guid? ServiceTaskId);

public record AlertTaskRequest(Guid? AssigneeId);

public record AnalyticsResponse(
    int ReadingCount, double? FilteredLevelCm, double? SmoothedFlowLpm,
    double? BaselineCurrentA, double? CurrentDeviationPercent, double PumpRuntimeHours,
    int FailureCount, double? MtbfHours);

public record HourlyAggregate(
    DateTimeOffset Hour, int Count, double MinLevelCm, double AverageFlowLpm,
    double MaxCurrentA);

public record CalibrationResponse(double BaselineCurrentA, int SampleCount);

public record DraftResponse(
    Guid Id, Guid? ServiceTaskId, Guid? AlertId, string Text, string Generator,
    DraftStatus Status, DateTimeOffset CreatedAt, DateTimeOffset? ReviewedAt);

public record DraftReviewRequest(bool Approve, [StringLength(8000)] string? Text);

public record InstructionsRequest([Required, StringLength(4000)] string Instructions);

/// <summary>Налаштування організації з допустимими межами.</summary>
public record SettingsDto(
    [Range(0, 100)] double LevelHysteresisCm,
    [Range(1, 21)] int FilterWindow,
    [Range(1, 600)] int DryRunSeconds,
    [Range(5, 100)] double CurrentDeviationPercent,
    [Range(1, 1440)] int OfflineAfterMinutes,
    [Range(10, 3600)] int CommandTtlSeconds,
    [Range(1, 3650)] int TelemetryRetentionDays,
    bool LanguageModelEnabled)
{
    public static SettingsDto From(OrganizationSettings item) => new(
        item.LevelHysteresisCm, item.FilterWindow, item.DryRunSeconds,
        item.CurrentDeviationPercent, item.OfflineAfterMinutes, item.CommandTtlSeconds,
        item.TelemetryRetentionDays, item.LanguageModelEnabled);

    public void ApplyTo(OrganizationSettings item)
    {
        item.LevelHysteresisCm = LevelHysteresisCm;
        item.FilterWindow = FilterWindow;
        item.DryRunSeconds = DryRunSeconds;
        item.CurrentDeviationPercent = CurrentDeviationPercent;
        item.OfflineAfterMinutes = OfflineAfterMinutes;
        item.CommandTtlSeconds = CommandTtlSeconds;
        item.TelemetryRetentionDays = TelemetryRetentionDays;
        item.LanguageModelEnabled = LanguageModelEnabled;
    }
}

public record ExportCircuit(
    [Required, StringLength(200)] string Name,
    [Range(0, 1000)] double MinWaterLevelCm,
    [Range(0, 10000)] double MinFlowLpm,
    [Range(1, 1440)] int MaxRunMinutes,
    [Required] List<ScheduleRequest> Schedules);

public record ExportObject(
    [Required, StringLength(200)] string Name,
    [EnumDataType(typeof(WaterObjectType))] WaterObjectType Type,
    [Required(AllowEmptyStrings = true), StringLength(200)] string Address,
    [Required, StringLength(200)] string TimeZone,
    [EnumDataType(typeof(UnitSystem))] UnitSystem UnitSystem,
    [Required(AllowEmptyStrings = true), StringLength(4000)] string Instructions,
    [Required] List<ExportCircuit> Circuits);

public record ExportDocument(
    int FormatVersion, DateTimeOffset ExportedAt, [Required] SettingsDto Settings,
    [Required, MaxLength(500)] List<ExportObject> Objects);

public record ImportResult(int Imported, int Skipped);

public record CertificateRequest(
    [Required, StringLength(200)] string Name,
    [Required, StringLength(8000)] string Pem);

public record CertificateResponse(
    Guid Id, string Name, string Subject, string Thumbprint, DateTimeOffset NotBefore,
    DateTimeOffset NotAfter, string State);

public record PasswordResetRequest(
    [Required, StringLength(100, MinimumLength = 8)] string Password);

public record AuditPage(int Total, int Page, int PageSize, List<AuditResponse> Items);

public record SystemStatusResponse(
    bool DatabaseAvailable, double UptimeHours, long DatabaseSizeBytes, int Organizations,
    int ActiveUsers, int Controllers, int OnlineControllers, int OpenAlerts,
    List<string> Backups);

public record FirmwareUploadRequest(
    [Required, StringLength(20)] string Version, [Required] string ImageBase64);

public record FirmwareReleaseResponse(
    Guid Id, string Version, int SizeBytes, string Sha256, bool IsActive,
    DateTimeOffset CreatedAt);

public record FirmwareOffer(string Version, int SizeBytes, string Sha256);

/// <summary>Налаштування, які IoT-клієнт отримує від сервера.</summary>
public record DeviceConfigResponse(
    Guid CircuitId, double MinWaterLevelCm, double MinFlowLpm, int MaxRunMinutes,
    double LevelHysteresisCm, int FilterWindow, int DryRunSeconds,
    double CurrentDeviationPercent, double? BaselineCurrentA, int CommandTtlSeconds,
    FirmwareOffer? Update);
