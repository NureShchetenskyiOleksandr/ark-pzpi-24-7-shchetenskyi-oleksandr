using System.ComponentModel.DataAnnotations;
using AquaContour.Api.Domain;

namespace AquaContour.Api.Contracts;

public record ServiceTaskRequest(
    Guid WaterObjectId,
    [Required, StringLength(200)] string Title,
    DateOnly DueDate,
    Guid? AssigneeId,
    [EnumDataType(typeof(ServiceTaskStatus))]
    ServiceTaskStatus Status = ServiceTaskStatus.Planned);

public record ServiceTaskResponse(
    Guid Id, Guid WaterObjectId, string Title, ServiceTaskStatus Status,
    DateOnly DueDate, Guid? AssigneeId);

public record ChecklistItemDto([Required, StringLength(200)] string Item, bool IsDone);

public record MeasurementDto(
    [Required, StringLength(100)] string Parameter,
    double Value,
    [Required, StringLength(20)] string Unit);

public record ServiceReportRequest(
    Guid ClientRequestId,
    [StringLength(4000)] string? Notes,
    DateTimeOffset PerformedAt,
    [Required] List<ChecklistItemDto> Checklist,
    [Required] List<MeasurementDto> Measurements);

public record ServiceReportResponse(
    Guid Id, Guid ServiceTaskId, Guid AuthorId, string Notes, DateTimeOffset PerformedAt,
    List<ChecklistItemDto> Checklist, List<MeasurementDto> Measurements);

public record PhotoUploadRequest(
    Guid ClientPhotoId,
    [Required, StringLength(40)] string ContentType,
    DateTimeOffset TakenAt,
    [Required] string DataBase64);

public record PhotoResponse(
    Guid Id, Guid ServiceTaskId, Guid ClientPhotoId, string ContentType, int SizeBytes,
    DateTimeOffset TakenAt);
