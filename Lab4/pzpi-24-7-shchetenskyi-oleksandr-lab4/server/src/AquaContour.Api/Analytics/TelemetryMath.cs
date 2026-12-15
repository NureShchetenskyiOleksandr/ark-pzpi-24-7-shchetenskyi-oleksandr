namespace AquaContour.Api.Analytics;

/// <summary>Один набір показів для обчислень.</summary>
public record Sample(DateTimeOffset At, double LevelCm, double FlowLpm, double CurrentA);

/// <summary>Математичне оброблення телеметрії. Чисті функції без доступу до БД.</summary>
public static class TelemetryMath
{
    /// <summary>Струм, вище якого помпа вважається ввімкненою.</summary>
    public const double PumpOnCurrentA = 0.1;

    /// <summary>
    /// Медіанний фільтр у ковзному вікні: поодинокий викид датчика
    /// не потрапляє на вихід.
    /// </summary>
    public static IReadOnlyList<double> MedianFilter(IReadOnlyList<double> values, int window)
    {
        var result = new double[values.Count];
        for (var i = 0; i < values.Count; i++)
        {
            var from = Math.Max(0, i - window + 1);
            result[i] = Median(values.Skip(from).Take(i - from + 1));
        }

        return result;
    }

    /// <summary>Ковзне середнє для згладжування шуму.</summary>
    public static IReadOnlyList<double> MovingAverage(IReadOnlyList<double> values, int window)
    {
        var result = new double[values.Count];
        var sum = 0.0;
        for (var i = 0; i < values.Count; i++)
        {
            sum += values[i];
            if (i >= window)
            {
                sum -= values[i - window];
            }

            result[i] = sum / Math.Min(i + 1, window);
        }

        return result;
    }

    public static double Median(IEnumerable<double> values)
    {
        var sorted = values.Order().ToArray();
        if (sorted.Length == 0)
        {
            throw new ArgumentException("No values.", nameof(values));
        }

        var middle = sorted.Length / 2;
        return sorted.Length % 2 == 1
            ? sorted[middle]
            : (sorted[middle - 1] + sorted[middle]) / 2;
    }

    /// <summary>Гістерезис, запуск: H не нижчий за Hmin + Δ.</summary>
    public static bool CanStart(double level, double minimum, double hysteresis) =>
        level >= minimum + hysteresis;

    /// <summary>Гістерезис, зупинка: H нижчий за Hmin.</summary>
    public static bool MustStop(double level, double minimum) => level < minimum;

    /// <summary>
    /// Тривалість останнього безперервного проміжку, коли помпа ввімкнена,
    /// а витрата Q нижча за Qmin. Зразки впорядковані за часом.
    /// </summary>
    public static TimeSpan DryRunDuration(IReadOnlyList<Sample> samples, double minFlow)
    {
        var tail = samples.Reverse()
            .TakeWhile(item => item.CurrentA > PumpOnCurrentA && item.FlowLpm < minFlow)
            .ToList();
        return tail.Count < 2 ? TimeSpan.Zero : tail[0].At - tail[^1].At;
    }

    /// <summary>Відносне відхилення струму δ = |I - Iбаз| / Iбаз у відсотках.</summary>
    public static double CurrentDeviationPercent(double current, double baseline) =>
        baseline <= 0 ? 0 : Math.Abs(current - baseline) / baseline * 100;

    /// <summary>
    /// Напрацювання помпи: сума інтервалів між сусідніми показами, на початку
    /// яких помпа працювала. Розриви зв'язку, довші за maxGap, не враховуються.
    /// </summary>
    public static TimeSpan PumpRuntime(IReadOnlyList<Sample> samples, TimeSpan maxGap)
    {
        var total = TimeSpan.Zero;
        for (var i = 1; i < samples.Count; i++)
        {
            var gap = samples[i].At - samples[i - 1].At;
            if (samples[i - 1].CurrentA > PumpOnCurrentA && gap <= maxGap)
            {
                total += gap;
            }
        }

        return total;
    }

    /// <summary>MTBF = Tроб / N; за відсутності відмов не визначений.</summary>
    public static double? MtbfHours(TimeSpan runtime, int failures) =>
        failures == 0 ? null : runtime.TotalHours / failures;
}
