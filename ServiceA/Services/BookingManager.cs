using Events.Rpc;
using Shared;

namespace ServiceA.Services;

public class BookingManager
{
    private readonly Capacity.CapacityClient client;
    private readonly SocketHub hub;
    private readonly Dictionary<Guid, Booking> bookings = new();
    private readonly SemaphoreSlim gate = new(1);

    public BookingManager(Capacity.CapacityClient client, SocketHub hub)
    {
        this.client = client;
        this.hub = hub;
    }

    public async Task<Booking> Create(string resourceId, int seats)
    {
        await gate.WaitAsync();

        try
        {
            var id = Guid.NewGuid();

            var result = await client.ReserveAsync(new ChangeRequest
            {
                BookingId = id.ToString(),
                ResourceId = resourceId,
                Seats = seats
            });

            var booking = new Booking(id, resourceId, seats);
            bookings.Add(id, booking);

            await hub.PublishAsync(resourceId, new
            {
                transactionId = id,
                resourceId,
                eventType = "created",
                remainingCapacity = result.Remaining
            });

            return booking;
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<Booking?> Get(Guid id)
    {
        await gate.WaitAsync();

        try
        {
            return bookings.GetValueOrDefault(id);
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task<Booking> Update(Guid id, int seats)
    {
        await gate.WaitAsync();

        try
        {
            if (!bookings.TryGetValue(id, out var booking))
                throw new KeyNotFoundException("Booking not found.");

            var result = await client.AdjustAsync(new ChangeRequest
            {
                BookingId = id.ToString(),
                Seats = seats
            });

            var updated = booking with { Seats = seats };
            bookings[id] = updated;

            await hub.PublishAsync(booking.ResourceId, new
            {
                transactionId = id,
                resourceId = booking.ResourceId,
                eventType = "updated",
                remainingCapacity = result.Remaining
            });

            return updated;
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task Cancel(Guid id)
    {
        await gate.WaitAsync();

        try
        {
            if (!bookings.TryGetValue(id, out var booking))
                throw new KeyNotFoundException("Booking not found.");

            var result = await client.ReleaseAsync(new ChangeRequest
            {
                BookingId = id.ToString()
            });

            bookings.Remove(id);

            await hub.PublishAsync(booking.ResourceId, new
            {
                transactionId = id,
                resourceId = booking.ResourceId,
                eventType = "cancelled",
                remainingCapacity = result.Remaining
            });
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task Reset()
    {
        await gate.WaitAsync();

        try
        {
            await client.ResetAsync(new ResetRequest());
            bookings.Clear();
            await hub.PublishResetAsync(client);
        }
        finally
        {
            gate.Release();
        }
    }
}
