namespace AquaContour.Api.Domain;

/// <summary>Роль користувача в межах організації.</summary>
public enum UserRole { Administrator, Owner, Operator, Technician }

/// <summary>Тип водного об'єкта.</summary>
public enum WaterObjectType { Pool, Fountain }

/// <summary>Система мір, у якій клієнт показує значення (у БД зберігаються метричні).</summary>
public enum UnitSystem { Metric, Us }

/// <summary>Взаємовиключні режими гідравлічного контуру.</summary>
public enum CircuitMode { Off, Circulation, Fountain, Service, EmergencyStop }

/// <summary>Стан команди керування.</summary>
public enum CommandStatus { Queued, Accepted, Completed, Rejected, Expired, Failed }

/// <summary>Стан сервісного завдання.</summary>
public enum ServiceTaskStatus { Planned, InProgress, Done, Closed }

/// <summary>Вид відхилення.</summary>
public enum AlertType
{
    DryRun, LowWaterLevel, CurrentAnomaly, CommandNotConfirmed, ControllerOffline,
    RunTimeExceeded
}

public enum AlertSeverity { Warning, Critical }

public enum AlertStatus { Open, Acknowledged, Resolved }

public enum DraftStatus { Draft, Approved, Rejected }
