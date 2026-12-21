using Shared;
using Xunit;

namespace Tests;

public class InsufficientCapacityTests
{
    private static CapacityManager CreateManager() =>
        new(new AssignmentConfig(
            4332,
            "Events",
            3,
            new[] { new Resource("4332-R1", 2) }
        ));

    [Fact]
    public void ReserveWithoutEnoughSeats_LeavesCapacityUnchanged()
    {
        var manager = CreateManager();
        manager.Reserve("4332-R1", 2);

        Assert.Throws<InvalidOperationException>(
            () => manager.Reserve("4332-R1", 1)
        );

        Assert.Equal(0, manager.GetAvailability("4332-R1"));
    }

    [Fact]
    public void UpdateWithoutEnoughSeats_LeavesBookingAndCapacityUnchanged()
    {
        var manager = CreateManager();
        var booking = manager.Reserve("4332-R1", 1);

        Assert.Throws<InvalidOperationException>(
            () => manager.Update(booking.Id, 3)
        );

        Assert.Equal(1, manager.GetAvailability("4332-R1"));
        Assert.Equal(1, manager.GetBooking(booking.Id).Seats);
    }
}
