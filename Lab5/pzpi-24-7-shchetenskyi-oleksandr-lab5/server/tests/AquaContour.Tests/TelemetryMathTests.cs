using AquaContour.Api.Analytics;
using AquaContour.Api.Services.Reports;

namespace AquaContour.Tests;

/// <summary>Модульні перевірки математичних методів без бази даних.</summary>
public class TelemetryMathTests
{
    private static readonly DateTimeOffset Start = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private static Sample At(int second, double flow, double current) =>
        new(Start.AddSeconds(second), 50, flow, current);

    [Fact]
    public void MedianFilter_RemovesSingleSpike()
    {
        var filtered = TelemetryMath.MedianFilter([50, 51, 2, 50, 51], 3);

        Assert.Equal(50, filtered[2]);
        Assert.Equal(50, filtered[3]);
    }

    [Fact]
    public void MovingAverage_UsesSlidingWindow()
    {
        var averaged = TelemetryMath.MovingAverage([2, 4, 6, 8], 2);

        Assert.Equal([2, 3, 5, 7], averaged);
    }

    [Theory]
    [InlineData(19.9, false, true)]
    [InlineData(21.0, false, false)]
    [InlineData(23.0, true, false)]
    public void Level_HasHysteresis(double level, bool canStart, bool mustStop)
    {
        Assert.Equal(canStart, TelemetryMath.CanStart(level, 20, 3));
        Assert.Equal(mustStop, TelemetryMath.MustStop(level, 20));
    }

    [Fact]
    public void DryRunDuration_CountsOnlyTrailingPeriodWithoutFlow()
    {
        Sample[] samples =
            [At(0, 0, 2), At(10, 40, 2), At(20, 1, 2), At(25, 0, 2), At(35, 0, 2)];

        Assert.Equal(15, TelemetryMath.DryRunDuration(samples, 10).TotalSeconds);
    }

    [Fact]
    public void Runtime_IgnoresIdlePumpAndLongGaps()
    {
        Sample[] samples =
            [At(0, 40, 2), At(60, 40, 2), At(120, 0, 0), At(180, 40, 2), At(4000, 40, 2)];

        var runtime = TelemetryMath.PumpRuntime(samples, TimeSpan.FromMinutes(5));

        Assert.Equal(120, runtime.TotalSeconds);
        Assert.Null(TelemetryMath.MtbfHours(runtime, 0));
        Assert.Equal(1.0 / 60, TelemetryMath.MtbfHours(runtime, 2)!.Value, 6);
    }

    [Fact]
    public void CurrentDeviation_IsRelativeToBaseline() =>
        Assert.Equal(50, TelemetryMath.CurrentDeviationPercent(3, 2), 6);

    [Theory]
    [InlineData("Додайте 200 г хлору", false)]
    [InlineData("Add 2 ml of algicide", false)]
    [InlineData("Концентрацію хлору має визначити відповідальна особа.", true)]
    [InlineData("Помпа працювала 15 с без потоку 0 л/хв.", true)]
    public void DraftGuard_BlocksChemicalDosing(string text, bool allowed) =>
        Assert.Equal(allowed, DraftGuard.IsAllowed(text));
}
