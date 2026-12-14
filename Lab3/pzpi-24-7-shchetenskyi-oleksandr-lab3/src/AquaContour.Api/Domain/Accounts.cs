namespace AquaContour.Api.Domain;

/// <summary>Організація - власник об'єктів і користувачів.</summary>
public class Organization
{
    public Guid Id { get; set; }
    public required string Name { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Обліковий запис користувача.</summary>
public class User
{
    public Guid Id { get; set; }
    public Guid OrganizationId { get; set; }
    public Organization? Organization { get; set; }
    public required string Email { get; set; }
    public string PasswordHash { get; set; } = string.Empty;
    public required string FullName { get; set; }
    public UserRole Role { get; set; }

    /// <summary>Мова інтерфейсу: "uk" або "en".</summary>
    public string Language { get; set; } = "uk";

    /// <summary>Ознака активності; вимкнений запис знеособлюється.</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>Тимчасове блокування адміністратором.</summary>
    public bool IsBlocked { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Запис журналу дій.</summary>
public class AuditLogEntry
{
    public long Id { get; set; }
    public Guid UserId { get; set; }
    public User? User { get; set; }
    public required string Action { get; set; }
    public required string EntityName { get; set; }
    public Guid EntityId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
