using AquaContour.Api.Data;
using AquaContour.Api.Domain;
using AquaContour.Api.Infrastructure;

namespace AquaContour.Api.Services;

/// <summary>Додає записи журналу дій у поточну одиницю роботи.</summary>
public class AuditTrail(AppDbContext db, CurrentUser currentUser)
{
    /// <summary>Запис зберігається тим самим SaveChanges, що й сама зміна.</summary>
    public void Add(string action, string entityName, Guid entityId) =>
        db.AuditLog.Add(new AuditLogEntry
        {
            UserId = currentUser.Id,
            Action = action,
            EntityName = entityName,
            EntityId = entityId,
            CreatedAt = DateTimeOffset.UtcNow
        });
}
