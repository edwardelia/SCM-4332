using Shared;
using Xunit;

namespace Tests;

public class ResetTests
{
    [Fact]
    public void Reset_RestoresInitialCapacity()
    {
        var config = new AssignmentConfig(
            4332,
            "Events",
            3,
            new[]
            {
                new Resource("4332-R1", 4352),
                new Resource("4332-R2", 4357),
                new Resource("4332-R3", 4362)
            }
        );

        var manager = new CapacityManager(config);

        manager.Reserve("4332-R1", 3);
        manager.Reserve("4332-R2", 2);

        manager.Reset();

        Assert.Equal(4352, manager.GetAvailability("4332-R1"));
        Assert.Equal(4357, manager.GetAvailability("4332-R2"));
        Assert.Equal(4362, manager.GetAvailability("4332-R3"));
    }
}
