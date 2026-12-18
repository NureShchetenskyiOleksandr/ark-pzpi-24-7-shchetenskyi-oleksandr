namespace AquaContour.Api.Domain;

/// <summary>Завдання з обслуговування об'єкта.</summary>
public class ServiceTask
{
    public Guid Id { get; set; }
    public Guid WaterObjectId { get; set; }
    public WaterObject? WaterObject { get; set; }
    public Guid? AssigneeId { get; set; }
    public User? Assignee { get; set; }
    public required string Title { get; set; }
    public ServiceTaskStatus Status { get; set; }
    public DateOnly DueDate { get; set; }
    public ServiceReport? Report { get; set; }
}

/// <summary>Акт виконаних робіт, що створюється (зокрема офлайн) техніком.</summary>
public class ServiceReport
{
    public Guid Id { get; set; }
    public Guid ServiceTaskId { get; set; }
    public ServiceTask? ServiceTask { get; set; }
    public Guid AuthorId { get; set; }
    public User? Author { get; set; }

    /// <summary>Ідентифікатор, виданий клієнтом: захищає від дублювання.</summary>
    public Guid ClientRequestId { get; set; }
    public string Notes { get; set; } = string.Empty;
    public DateTimeOffset PerformedAt { get; set; }
    public List<ChecklistEntry> Checklist { get; set; } = [];
    public List<Measurement> Measurements { get; set; } = [];
}

/// <summary>Пункт чек-листа акта.</summary>
public class ChecklistEntry
{
    public Guid Id { get; set; }
    public Guid ServiceReportId { get; set; }
    public required string Item { get; set; }
    public bool IsDone { get; set; }
}

/// <summary>Ручне вимірювання, внесене до акта.</summary>
public class Measurement
{
    public Guid Id { get; set; }
    public Guid ServiceReportId { get; set; }
    public required string Parameter { get; set; }
    public double Value { get; set; }
    public required string Unit { get; set; }
}

/// <summary>Фотографія, додана техніком до завдання (зокрема офлайн).</summary>
public class ServicePhoto
{
    public Guid Id { get; set; }
    public Guid ServiceTaskId { get; set; }
    public ServiceTask? ServiceTask { get; set; }
    public Guid AuthorId { get; set; }

    /// <summary>Ідентифікатор, виданий застосунком: повторне надсилання не створює дубліката.</summary>
    public Guid ClientPhotoId { get; set; }
    public required string ContentType { get; set; }
    public int SizeBytes { get; set; }
    public DateTimeOffset TakenAt { get; set; }
    public required byte[] Data { get; set; }
}
