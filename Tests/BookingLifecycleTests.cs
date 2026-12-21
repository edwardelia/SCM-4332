using Shared;
using Xunit;

namespace Tests;

public class BookingLifecycleTests
{
    private CapacityManager CreateManager()
    {
        return new CapacityManager(
            new AssignmentConfig(
                4332,
                "Events",
                3,
                new[] { new Resource("4332-R1", 4352) }
            )
        );
    }

    [Fact]
    public void UpdateBooking_ChangesAvailability()
    {
        var manager = CreateManager();
        var booking = manager.Reserve("4332-R1", 2);

        manager.Update(booking.Id, 3);

        Assert.Equal(4349, manager.GetAvailability("4332-R1"));
    }

    [Fact]
    public void CancelBooking_RestoresAvailability()
    {
        var manager = CreateManager();
        var booking = manager.Reserve("4332-R1", 3);

        manager.Release(booking.Id);

        Assert.Equal(4352, manager.GetAvailability("4332-R1"));
    }

    [Fact]
    public void CancelTwice_IsRejected()
    {
        var manager = CreateManager();
        var booking = manager.Reserve("4332-R1", 2);

        manager.Release(booking.Id);

        Assert.Throws<ArgumentException>(
            () => manager.Release(booking.Id)
        );

        Assert.Equal(4352, manager.GetAvailability("4332-R1"));
    }
}
