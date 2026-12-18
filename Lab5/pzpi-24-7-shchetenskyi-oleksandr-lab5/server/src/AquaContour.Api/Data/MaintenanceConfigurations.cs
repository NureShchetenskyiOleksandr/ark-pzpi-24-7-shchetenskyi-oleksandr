using AquaContour.Api.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace AquaContour.Api.Data;

public class ServiceTaskConfiguration : IEntityTypeConfiguration<ServiceTask>
{
    public void Configure(EntityTypeBuilder<ServiceTask> builder)
    {
        builder.HasOne(task => task.Assignee).WithMany()
            .HasForeignKey(task => task.AssigneeId)
            .OnDelete(DeleteBehavior.SetNull);
        builder.HasIndex(task => new { task.WaterObjectId, task.DueDate });
    }
}

public class ServiceReportConfiguration : IEntityTypeConfiguration<ServiceReport>
{
    public void Configure(EntityTypeBuilder<ServiceReport> builder)
    {
        builder.Property(report => report.Notes).HasMaxLength(4000);
        builder.HasIndex(report => report.ClientRequestId).IsUnique();
        builder.HasOne(report => report.ServiceTask)
            .WithOne(task => task.Report)
            .HasForeignKey<ServiceReport>(report => report.ServiceTaskId);
        builder.HasOne(report => report.Author).WithMany()
            .HasForeignKey(report => report.AuthorId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class ServicePhotoConfiguration : IEntityTypeConfiguration<ServicePhoto>
{
    public void Configure(EntityTypeBuilder<ServicePhoto> builder)
    {
        builder.HasIndex(item => new { item.ServiceTaskId, item.ClientPhotoId }).IsUnique();
        builder.Property(item => item.ContentType).HasMaxLength(40);
        builder.HasOne(item => item.ServiceTask).WithMany()
            .HasForeignKey(item => item.ServiceTaskId).OnDelete(DeleteBehavior.Cascade);
    }
}
