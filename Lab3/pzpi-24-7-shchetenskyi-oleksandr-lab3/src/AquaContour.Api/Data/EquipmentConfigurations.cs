using AquaContour.Api.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AquaContour.Api.Data;

public class WaterObjectConfiguration : IEntityTypeConfiguration<WaterObject>
{
    public void Configure(EntityTypeBuilder<WaterObject> builder)
    {
        builder.HasIndex(item => item.QrCode).IsUnique();
        builder.Property(item => item.Instructions).HasMaxLength(4000);
        builder.HasOne(item => item.Organization).WithMany()
            .HasForeignKey(item => item.OrganizationId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

public class CircuitConfiguration : IEntityTypeConfiguration<Circuit>
{
    public void Configure(EntityTypeBuilder<Circuit> builder)
    {
        // Граничні значення перевіряє і сама БД, а не лише API.
        builder.ToTable(table => table.HasCheckConstraint(
            "CK_Circuits_Limits",
            "\"MinWaterLevelCm\" >= 0 AND \"MinFlowLpm\" >= 0 " +
            "AND \"MaxRunMinutes\" BETWEEN 1 AND 1440"));
        builder.HasIndex(circuit => new { circuit.WaterObjectId, circuit.Name })
            .IsUnique();
    }
}

public class ControllerConfiguration : IEntityTypeConfiguration<Controller>
{
    public void Configure(EntityTypeBuilder<Controller> builder)
    {
        builder.HasIndex(controller => controller.SerialNumber).IsUnique();
        builder.HasIndex(controller => controller.ApiKeyHash).IsUnique();
        // Зв'язок «один до одного»: у контуру не більше одного контролера.
        builder.HasOne(controller => controller.Circuit)
            .WithOne(circuit => circuit.Controller)
            .HasForeignKey<Controller>(controller => controller.CircuitId);
    }
}

public class ScheduleConfiguration : IEntityTypeConfiguration<Schedule>
{
    public void Configure(EntityTypeBuilder<Schedule> builder)
    {
        builder.ToTable(table => table.HasCheckConstraint(
            "CK_Schedules_Duration", "\"DurationMinutes\" BETWEEN 1 AND 1440"));
        builder.HasIndex(item => new { item.CircuitId, item.DayOfWeek, item.StartTime })
            .IsUnique();
    }
}

public class CommandConfiguration : IEntityTypeConfiguration<Command>
{
    public void Configure(EntityTypeBuilder<Command> builder)
    {
        builder.HasIndex(command => new { command.CircuitId, command.Status });
        // Користувача з історією команд не можна вилучити фізично.
        builder.HasOne(command => command.RequestedByUser).WithMany()
            .HasForeignKey(command => command.RequestedByUserId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class TelemetryConfiguration : IEntityTypeConfiguration<TelemetryReading>
{
    public void Configure(EntityTypeBuilder<TelemetryReading> builder)
    {
        builder.HasIndex(item => new { item.ControllerId, item.MessageId }).IsUnique();
        builder.HasIndex(item => new { item.ControllerId, item.RecordedAt });
    }
}
