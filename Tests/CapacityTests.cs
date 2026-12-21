using Shared;
using Xunit;

namespace Tests;

public class CapacityTests
{
    private CapacityManager CreateManager()
    {
        var config = new AssignmentConfig(
            4332,
            "Events",
            3,
            new[] { new Resource("4332-R1", 4352) }
        );

        return new CapacityManager(config);
    }

    [Fact]
    public void ReserveThreeSeats_ReducesAvailability()
    {
        var manager = CreateManager();

        manager.Reserve("4332-R1", 3);

        Assert.Equal(4349, manager.GetAvailability("4332-R1"));
    }

    [Fact]
    public void ReserveFourSeats_IsRejected()
    {
        var manager = CreateManager();

        Assert.Throws<ArgumentException>(
            () => manager.Reserve("4332-R1", 4)
        );

        Assert.Equal(4352, manager.GetAvailability("4332-R1"));
    }
}
