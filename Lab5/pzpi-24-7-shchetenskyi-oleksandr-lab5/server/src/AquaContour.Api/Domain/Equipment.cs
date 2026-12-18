namespace AquaContour.Api.Domain;

/// <summary>Басейн або фонтан.</summary>
public class WaterObject
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }
    public Organization? Organization { get; set; }
    public required string Name { get; set; }
    public WaterObjectType Type { get; set; }
    public string Address { get; set; } = string.Empty;

    /// <summary>Часовий пояс у форматі IANA, наприклад "Europe/Kyiv".</summary>
    public required string TimeZone { get; set; }
    public UnitSystem UnitSystem { get; set; }

    /// <summary>Значення QR-коду для ідентифікації на місці.</summary>
    public required string QrCode { get; set; }
    public List<Circuit> Circuits { get; set; } = [];

    /// <summary>Інструкції власника з обслуговування.</summary>
    public string Instructions { get; set; } = string.Empty;
}

/// <summary>Гідравлічний контур об'єкта.</summary>
public class Circuit
{
    public Guid Id { get; set; }
    public Guid WaterObjectId { get; set; }
    public WaterObject? WaterObject { get; set; }
    public required string Name { get; set; }
    public CircuitMode Mode { get; set; }
    public double MinWaterLevelCm { get; set; }
    public double MinFlowLpm { get; set; }
    public int MaxRunMinutes { get; set; }
    public Controller? Controller { get; set; }

    /// <summary>Струм справної помпи, визначений калібруванням.</summary>
    public double? BaselineCurrentA { get; set; }
    public DateTimeOffset? ModeChangedAt { get; set; }
}

/// <summary>IoT-контролер, прив'язаний до одного контуру.</summary>
public class Controller
{
    public Guid Id { get; set; }
    public Guid CircuitId { get; set; }
    public Circuit? Circuit { get; set; }
    public required string SerialNumber { get; set; }

    /// <summary>SHA-256 від ключа пристрою; сам ключ не зберігається.</summary>
    public required string ApiKeyHash { get; set; }
    public DateTimeOffset? LastSeenAt { get; set; }

    /// <summary>Версія мікропрограми, про яку повідомив пристрій.</summary>
    public string? FirmwareVersion { get; set; }
}

/// <summary>Один запуск контуру за тижневим розкладом.</summary>
public class Schedule
{
    public Guid Id { get; set; }
    public Guid CircuitId { get; set; }
    public Circuit? Circuit { get; set; }
    public DayOfWeek DayOfWeek { get; set; }
    public TimeOnly StartTime { get; set; }
    public int DurationMinutes { get; set; }
    public CircuitMode Mode { get; set; }
    public bool IsEnabled { get; set; } = true;
}

/// <summary>Команда зміни режиму контуру.</summary>
public class Command
{
    public Guid Id { get; set; }
    public Guid CircuitId { get; set; }
    public Circuit? Circuit { get; set; }
    /// <summary>Порожнє значення - команду створив автоматичний захист.</summary>
    public Guid? RequestedByUserId { get; set; }
    public User? RequestedByUser { get; set; }
    public CircuitMode Mode { get; set; }
    public CommandStatus Status { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public string? FailureReason { get; set; }

    /// <summary>Час підтвердження запуску показами датчиків.</summary>
    public DateTimeOffset? ConfirmedAt { get; set; }
}

/// <summary>Покази датчиків контролера в певний момент часу.</summary>
public class TelemetryReading
{
    public long Id { get; set; }
    public Guid ControllerId { get; set; }
    public Controller? Controller { get; set; }

    /// <summary>Ідентифікатор повідомлення, за яким відкидаються повтори.</summary>
    public Guid MessageId { get; set; }
    public DateTimeOffset RecordedAt { get; set; }
    public double WaterLevelCm { get; set; }
    public double TemperatureC { get; set; }
    public double FlowLpm { get; set; }
    public double PumpCurrentA { get; set; }
}
