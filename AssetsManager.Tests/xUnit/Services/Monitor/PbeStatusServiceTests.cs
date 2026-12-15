using System;
using System.Net.Http;
using AssetsManager.Services.Monitor;
using AssetsManager.Tests.xUnit.Infrastructure;
using AssetsManager.Utils;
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

    [Fact]
    public void SimulatesFullRiotPbeMaintenanceLifecycleWithSingleStartAndEndNotification()
    {
        using var bridge = new AssetsManagerTestBridge();
        using var client = new HttpClient();
        var service = new PbeStatusService(client, bridge.LogService, new AppSettings());

        const string activeMaintenanceJson = """
            {
              "maintenances": [
                {
                  "updates": [
                    {
                      "translations": [
                        {
                          "locale": "en_US",
                          "content": "On 12/15/2026 11:30 PST the game will be unavailable for planned maintenance. We estimate the game will be unavailable for approximately 2 hours."
                        }
                      ]
                    }
                  ]
                }
              ]
            }
            """;
        const string onlineJson = """{ "maintenances": [] }""";

        string lastStatus = "ONLINE";

        // 1. Announced before start (10:41 PST / 19:41 CET) -> notifies once
        var beforeStart = new DateTimeOffset(2026, 12, 15, 10, 41, 0, TimeSpan.FromHours(-8));
        string status1 = service.ExtractConciseStatus(activeMaintenanceJson, beforeStart);
        string full1 = service.ExtractStatus(activeMaintenanceJson);
        string alert1 = PbeStatusService.ResolveNotificationMessage(lastStatus, status1, full1);
        lastStatus = status1;

        Assert.StartsWith("Maintenance starts at ", status1);
        Assert.NotNull(alert1);
        Assert.Contains("12/15/2026 11:30 PST", alert1);
        Assert.Contains("your timezone", alert1);

        // 2. Crosses start time (11:31 PST / 20:31 CET) -> updates status to "started", no duplicate alert
        var afterStart = new DateTimeOffset(2026, 12, 15, 11, 31, 0, TimeSpan.FromHours(-8));
        string status2 = service.ExtractConciseStatus(activeMaintenanceJson, afterStart);
        string full2 = service.ExtractStatus(activeMaintenanceJson);
        string alert2 = PbeStatusService.ResolveNotificationMessage(lastStatus, status2, full2);
        lastStatus = status2;

        Assert.StartsWith("Maintenance started at ", status2);
        Assert.Null(alert2);

        // 3. Maintenance ends (12:31 PST / 21:31 CET) -> notifies ended once
        var afterEnd = new DateTimeOffset(2026, 12, 15, 12, 31, 0, TimeSpan.FromHours(-8));
        string status3 = service.ExtractConciseStatus(onlineJson, afterEnd);
        string full3 = service.ExtractStatus(onlineJson);
        string alert3 = PbeStatusService.ResolveNotificationMessage(lastStatus, status3, full3);

        Assert.Equal("ONLINE", status3);
        Assert.Equal("PBE Status: Maintenance ended.", alert3);
    }
}
