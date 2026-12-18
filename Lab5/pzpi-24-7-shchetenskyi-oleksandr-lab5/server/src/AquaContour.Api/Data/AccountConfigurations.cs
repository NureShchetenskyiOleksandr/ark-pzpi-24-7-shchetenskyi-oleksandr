using AquaContour.Api.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AquaContour.Api.Data;

/// <summary>Обмеження таблиці користувачів.</summary>
public class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> builder)
    {
        builder.HasIndex(user => user.Email).IsUnique();
        builder.Property(user => user.Language).HasMaxLength(2);
        builder.HasOne(user => user.Organization).WithMany()
            .HasForeignKey(user => user.OrganizationId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

/// <summary>Журнал дій: індекс за часом для швидкого перегляду.</summary>
public class AuditLogConfiguration : IEntityTypeConfiguration<AuditLogEntry>
{
    public void Configure(EntityTypeBuilder<AuditLogEntry> builder)
    {
        builder.ToTable("AuditLog");
        builder.HasIndex(entry => new { entry.UserId, entry.CreatedAt });
    }
}
