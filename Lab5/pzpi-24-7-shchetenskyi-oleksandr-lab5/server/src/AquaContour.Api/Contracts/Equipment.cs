using System.ComponentModel.DataAnnotations;
using AquaContour.Api.Domain;

namespace AquaContour.Api.Contracts;

public record WaterObjectRequest(
    [Required, StringLength(200)] string Name,
    [EnumDataType(typeof(WaterObjectType))] WaterObjectType Type,
    [StringLength(200)] string? Address,
    [Required] string TimeZone,
    [EnumDataType(typeof(UnitSystem))] UnitSystem UnitSystem);

public record WaterObjectResponse(
    Guid Id, string Name, WaterObjectType Type, string Address, string TimeZone,
    UnitSystem UnitSystem, string QrCode);

public record CircuitRequest(
    [Required, StringLength(200)] string Name,
    [Range(0, 1000)] double MinWaterLevelCm,
    [Range(0, 10000)] double MinFlowLpm,
    [Range(1, 1440)] int MaxRunMinutes);

public record CircuitResponse(
    Guid Id, Guid WaterObjectId, string Name, CircuitMode Mode, double MinWaterLevelCm,
    double MinFlowLpm, int MaxRunMinutes, string? ControllerSerialNumber,
    string? ControllerFirmwareVersion = null);

public record ControllerRequest([Required, StringLength(100)] string SerialNumber);

/// <summary>Ключ пристрою повертається лише один раз, під час прив'язування.</summary>
public record ControllerResponse(Guid Id, string SerialNumber, string DeviceKey);

public record ScheduleRequest(
    [EnumDataType(typeof(DayOfWeek))] DayOfWeek DayOfWeek,
    TimeOnly StartTime,
    [Range(1, 1440)] int DurationMinutes,
    [EnumDataType(typeof(CircuitMode))] CircuitMode Mode,
    bool IsEnabled = true);

public record ScheduleResponse(
    Guid Id, DayOfWeek DayOfWeek, TimeOnly StartTime, int DurationMinutes,
    CircuitMode Mode, bool IsEnabled);

public record CommandRequest([EnumDataType(typeof(CircuitMode))] CircuitMode Mode);

public record CommandResponse(
    Guid Id, Guid CircuitId, CircuitMode Mode, CommandStatus Status,
    DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt, DateTimeOffset? CompletedAt,
    string? FailureReason);

public record CommandResultRequest(bool Succeeded, [StringLength(200)] string? Reason);

public record ReadingRequest(
    Guid MessageId,
    DateTimeOffset RecordedAt,
    [Range(0, 1000)] double WaterLevelCm,
    [Range(-40, 100)] double TemperatureC,
    [Range(0, 10000)] double FlowLpm,
    [Range(0, 100)] double PumpCurrentA);

public record TelemetryBatchRequest(
    [Required, MinLength(1), MaxLength(500)] List<ReadingRequest> Readings);

public record TelemetryBatchResponse(int Accepted, int Duplicates);

public record ReadingResponse(
    DateTimeOffset RecordedAt, double WaterLevelCm, double TemperatureC,
    double FlowLpm, double PumpCurrentA);

public record StatisticsResponse(
    int ReadingCount, double? AverageTemperatureC, double? AverageFlowLpm,
    double? MinimumWaterLevelCm, int CompletedCommands, int ClosedTasks);
