using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace AquaContour.Api.Infrastructure;

public record LogRecord(
    DateTimeOffset At, LogLevel Level, string Category, string Message, string? Error);

/// <summary>Кільцевий буфер останніх записів системного журналу.</summary>
public sealed class LogBuffer : ILoggerProvider
{
    private const int Capacity = 500;
    private readonly ConcurrentQueue<LogRecord> records = new();

    public IEnumerable<LogRecord> Read(LogLevel minimum, int limit) =>
        records.Where(item => item.Level >= minimum).Reverse().Take(limit);

    public ILogger CreateLogger(string categoryName) => new Writer(this, categoryName);

    public void Dispose()
    {
    }

    private void Add(LogRecord record)
    {
        records.Enqueue(record);
        while (records.Count > Capacity)
        {
            records.TryDequeue(out _);
        }
    }

    private sealed class Writer(LogBuffer buffer, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state,
            Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel))
            {
                // Лише тип і текст винятку, без стека та даних запиту.
                buffer.Add(new LogRecord(DateTimeOffset.UtcNow, logLevel, category,
                    formatter(state, exception), exception is null
                        ? null : $"{exception.GetType().Name}: {exception.Message}"));
            }
        }
    }
}

/// <summary>Доступ оператора платформи за окремим ключем X-System-Key.</summary>
public class SystemKeyFilter(IConfiguration configuration) : IAuthorizationFilter
{
    public const string Header = "X-System-Key";

    public void OnAuthorization(AuthorizationFilterContext context)
    {
        var expected = configuration["System:AdminKey"];
        var actual = context.HttpContext.Request.Headers[Header].ToString();
        // Порівняння за сталий час; без налаштованого ключа доступ закрито.
        var isValid = expected is { Length: >= 16 }
            && CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(expected), Encoding.UTF8.GetBytes(actual));
        if (!isValid)
        {
            context.Result = new UnauthorizedResult();
        }
    }
}
