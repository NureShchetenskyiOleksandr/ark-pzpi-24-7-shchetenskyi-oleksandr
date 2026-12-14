using AquaContour.Api.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AquaContour.Api.Data;

public class SettingsConfiguration : IEntityTypeConfiguration<OrganizationSettings>
{
    public void Configure(EntityTypeBuilder<OrganizationSettings> builder)
    {
        builder.HasKey(item => item.OrganizationId);
        builder.HasOne<Organization>().WithOne()
            .HasForeignKey<OrganizationSettings>(item => item.OrganizationId);
    }
}

public class AlertConfiguration : IEntityTypeConfiguration<Alert>
{
    public void Configure(EntityTypeBuilder<Alert> builder)
    {
        builder.Property(item => item.Type).HasMaxLength(30);
        builder.Property(item => item.Message).HasMaxLength(500);
        builder.HasOne(item => item.Circuit).WithMany()
            .HasForeignKey(item => item.CircuitId);
        // Не більше одного незакритого сповіщення кожного виду на контур.
        builder.HasIndex(item => new { item.CircuitId, item.Type })
            .IsUnique()
            .HasFilter("\"Status\" <> 'Resolved'");
    }
}

public class ReportDraftConfiguration : IEntityTypeConfiguration<ReportDraft>
{
    public void Configure(EntityTypeBuilder<ReportDraft> builder)
    {
        builder.Property(item => item.Text).HasMaxLength(8000);
        builder.HasOne<Organization>().WithMany()
            .HasForeignKey(item => item.OrganizationId);
    }
}

public class CertificateConfiguration : IEntityTypeConfiguration<Certificate>
{
    public void Configure(EntityTypeBuilder<Certificate> builder)
    {
        builder.HasIndex(item => new { item.OrganizationId, item.Thumbprint }).IsUnique();
        builder.HasOne<Organization>().WithMany()
            .HasForeignKey(item => item.OrganizationId);
    }
}
