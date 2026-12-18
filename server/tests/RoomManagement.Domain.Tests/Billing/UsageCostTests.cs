using RoomManagement.Domain.Billing;

namespace RoomManagement.Domain.Tests.Billing;

public class UsageCostTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(-5, 0)]
    [InlineData(60, 60)]
    [InlineData(90, 90)]
    public void BilledMinutes_WholeMinutes_AreCharged(int minutes, int expected) =>
        Assert.Equal(expected, UsageCost.BilledMinutes(TimeSpan.FromMinutes(minutes)));

    [Fact]
    public void BilledMinutes_ABegunMinute_CountsAsWhole() =>
        Assert.Equal(2, UsageCost.BilledMinutes(TimeSpan.FromSeconds(61)));

    [Fact]
    public void Calculate_OneHour_IsTheHourlyRate() =>
        Assert.Equal(24.00m, UsageCost.Calculate(24m, TimeSpan.FromHours(1)));

    [Fact]
    public void Calculate_IsProportionalToTheMinutes() =>
        Assert.Equal(18.00m, UsageCost.Calculate(24m, TimeSpan.FromMinutes(45)));

    [Fact]
    public void Calculate_RoundsToWholeRappen()
    {
        // 25 CHF/h for 7 minutes is 2.9166...
        Assert.Equal(2.92m, UsageCost.Calculate(25m, TimeSpan.FromMinutes(7)));
        // 0.05 CHF/h for 30 minutes is exactly 0.025, which rounds up.
        Assert.Equal(0.03m, UsageCost.Calculate(0.05m, TimeSpan.FromMinutes(30)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    public void Calculate_WithoutARate_IsFree(int rate) =>
        Assert.Equal(0m, UsageCost.Calculate(rate, TimeSpan.FromHours(3)));

    [Fact]
    public void Calculate_NoTime_IsFree() =>
        Assert.Equal(0m, UsageCost.Calculate(24m, TimeSpan.Zero));
}
