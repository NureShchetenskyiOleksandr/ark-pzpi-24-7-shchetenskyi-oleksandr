namespace AquaContour.Api.Domain;

/// <summary>Параметри організації, які змінює адміністратор.</summary>
public class OrganizationSettings
{
    public Guid OrganizationId { get; set; }

    /// <summary>Запас рівня Δ понад мінімум, потрібний для запуску помпи.</summary>
    public double LevelHysteresisCm { get; set; } = 3;

    /// <summary>Розмір вікна медіанного фільтра та ковзного середнього.</summary>
    public int FilterWindow { get; set; } = 3;

    /// <summary>Допустима тривалість роботи без потоку, с.</summary>
    public int DryRunSeconds { get; set; } = 10;
    public double CurrentDeviationPercent { get; set; } = 25;
    public int OfflineAfterMinutes { get; set; } = 5;
    public int CommandTtlSeconds { get; set; } = 120;
    public int TelemetryRetentionDays { get; set; } = 90;
    public bool LanguageModelEnabled { get; set; } = true;
}

/// <summary>Сповіщення про відхилення в роботі контуру.</summary>
public class Alert
{
    public Guid Id { get; set; }
    public Guid CircuitId { get; set; }
    public Circuit? Circuit { get; set; }
    public AlertType Type { get; set; }
    public AlertSeverity Severity { get; set; }
    public AlertStatus Status { get; set; }
    public required string Message { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public Guid? AcknowledgedByUserId { get; set; }
    public DateTimeOffset? AcknowledgedAt { get; set; }
    public DateTimeOffset? ResolvedAt { get; set; }
    public Guid? ServiceTaskId { get; set; }
}

/// <summary>Чернетка тексту, яку підтверджує людина.</summary>
public class ReportDraft
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }
    public Guid? ServiceTaskId { get; set; }
    public Guid? AlertId { get; set; }
    public required string Text { get; set; }

    /// <summary>Назва мовної моделі або "template".</summary>
    public required string Generator { get; set; }
    public DraftStatus Status { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public Guid? ReviewedByUserId { get; set; }
    public DateTimeOffset? ReviewedAt { get; set; }
}

/// <summary>Зареєстрований сертифікат X.509 (зберігається лише відкрита частина).</summary>
public class Certificate
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }
    public required string Name { get; set; }
    public required string Subject { get; set; }
    public required string Thumbprint { get; set; }
    public DateTimeOffset NotBefore { get; set; }
    public DateTimeOffset NotAfter { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
}

/// <summary>Випуск мікропрограми IoT-клієнта, який адміністратор завантажує на сервер.</summary>
public class FirmwareRelease
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }

    /// <summary>Версія у форматі «основна.мала.виправлення».</summary>
    public required string Version { get; set; }

    /// <summary>Шістнадцяткове значення SHA-256 від образу.</summary>
    public required string Sha256 { get; set; }
    public int SizeBytes { get; set; }
    public required byte[] Image { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
}
