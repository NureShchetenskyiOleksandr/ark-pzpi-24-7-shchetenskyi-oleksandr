using AquaContour.Api.Domain;
using Microsoft.EntityFrameworkCore;

namespace AquaContour.Api.Data;

/// <summary>Контекст ORM: набори сутностей та їх відображення на таблиці.</summary>
public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Organization> Organizations => Set<Organization>();
    public DbSet<User> Users => Set<User>();
    public DbSet<AuditLogEntry> AuditLog => Set<AuditLogEntry>();
    public DbSet<WaterObject> WaterObjects => Set<WaterObject>();
    public DbSet<Circuit> Circuits => Set<Circuit>();
    public DbSet<Controller> Controllers => Set<Controller>();
    public DbSet<Schedule> Schedules => Set<Schedule>();
    public DbSet<Command> Commands => Set<Command>();
    public DbSet<TelemetryReading> TelemetryReadings => Set<TelemetryReading>();
    public DbSet<ServiceTask> ServiceTasks => Set<ServiceTask>();
    public DbSet<ServiceReport> ServiceReports => Set<ServiceReport>();
    public DbSet<ServicePhoto> ServicePhotos => Set<ServicePhoto>();
    public DbSet<ChecklistEntry> ChecklistEntries => Set<ChecklistEntry>();
    public DbSet<Measurement> Measurements => Set<Measurement>();
    public DbSet<OrganizationSettings> Settings => Set<OrganizationSettings>();
    public DbSet<Alert> Alerts => Set<Alert>();
    public DbSet<ReportDraft> ReportDrafts => Set<ReportDraft>();
    public DbSet<Certificate> Certificates => Set<Certificate>();
    public DbSet<FirmwareRelease> FirmwareReleases => Set<FirmwareRelease>();

    /// <summary>Переліки зберігаються рядками, щоб БД лишалася читабельною.</summary>
    protected override void ConfigureConventions(ModelConfigurationBuilder builder)
    {
        builder.Properties<Enum>().HaveConversion<string>().HaveMaxLength(20);
        builder.Properties<string>().HaveMaxLength(200);
    }

    protected override void OnModelCreating(ModelBuilder builder) =>
        builder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
}
