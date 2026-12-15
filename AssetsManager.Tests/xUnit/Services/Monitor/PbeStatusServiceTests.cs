using AssetsManager.Services.Monitor;
using Xunit;

namespace AssetsManager.Tests.xUnit.Services.Monitor;

public sealed class PbeStatusServiceTests
{
    [Theory]
    [InlineData("Maintenance starts at 20:30", "Maintenance started at 20:30", true)]
    [InlineData("Maintenance starts at 20:30", "Maintenance started at 21:00", false)]
    [InlineData("ONLINE", "Maintenance started at 20:30", false)]
    [InlineData("ONLINE", "Maintenance starts at 20:30", false)]
    [InlineData("Maintenance started at 20:30", "ONLINE", false)]
    public void DetectsSameMaintenanceStartTransition(string previous, string current, bool expected)
    {
        Assert.Equal(expected, PbeStatusService.IsSameMaintenanceTransition(previous, current));
    }

    [Theory]
    [InlineData("ONLINE", "Maintenance starts at 20:30", "Full maintenance notice", "Full maintenance notice")]
    [InlineData("Maintenance starts at 20:30", "Maintenance started at 20:30", "Full maintenance notice", null)]
    [InlineData("Maintenance starts at 20:30", "Maintenance starts at 21:00", "Rescheduled notice", "Rescheduled notice")]
    [InlineData("ONLINE", "Maintenance started at 20:30", "Full maintenance notice", "Full maintenance notice")]
    [InlineData("Maintenance started at 20:30", "ONLINE", "", "PBE Status: Maintenance ended.")]
    [InlineData("Maintenance starts at 20:30", "ONLINE", "", "PBE Status: Maintenance ended.")]
    [InlineData("ONLINE", "ONLINE", "", null)]
    public void ResolvesNotificationMessageWithoutDuplicateStartAlert(
        string previous,
        string current,
        string fullStatus,
        string expectedNotification)
    {
        Assert.Equal(expectedNotification, PbeStatusService.ResolveNotificationMessage(previous, current, fullStatus));
    }
}
