namespace Shared;

public class CapacityManager
{
    private readonly Dictionary<string, int> available;
    private readonly Dictionary<Guid, Booking> bookings = new();
    private readonly Dictionary<string, int> initial;
    private readonly int maxSeats;
    private readonly object gate = new();

    public CapacityManager(AssignmentConfig config)
    {
        maxSeats = config.MaxSeatsPerBooking;
        initial = config.Resources.ToDictionary(
            r => r.Id,
            r => r.Capacity
        );

        available = config.Resources.ToDictionary(
            r => r.Id,
            r => r.Capacity
        );
    }

    public int GetAvailability(string resourceId)
    {
        lock (gate)
        {
            if (!available.TryGetValue(resourceId, out int seats))
                throw new ArgumentException("Resource not found.");

            return seats;
        }
    }

    public Booking Reserve(string resourceId, int seats, Guid? id = null)
    {
        lock (gate)
        {
            if (seats < 1 || seats > maxSeats)
                throw new ArgumentException("Invalid seat count.");

            if (!available.TryGetValue(resourceId, out int remaining))
                throw new ArgumentException("Resource not found.");

            if (remaining < seats)
                throw new InvalidOperationException("Insufficient capacity.");

            if (id.HasValue && (id.Value == Guid.Empty || bookings.ContainsKey(id.Value)))
                throw new ArgumentException("Invalid or duplicate booking ID.");

            var booking = new Booking(
                id ?? Guid.NewGuid(),
                resourceId,
                seats
            );

            available[resourceId] -= seats;
            bookings.Add(booking.Id, booking);

            return booking;
        }
    }

    public Booking GetBooking(Guid id)
    {
        lock (gate)
        {
            if (!bookings.TryGetValue(id, out var booking))
                throw new ArgumentException("Booking not found.");

            return booking;
        }
    }

    public void Reset()
    {
        lock (gate)
        {
            bookings.Clear();

            foreach (var resource in initial)
                available[resource.Key] = resource.Value;
        }
    }

    public void Release(Guid id)
    {
        lock (gate)
        {
            if (!bookings.TryGetValue(id, out var booking))
                throw new ArgumentException("Booking not found.");

            available[booking.ResourceId] += booking.Seats;
            bookings.Remove(id);
        }
    }

    public Booking Update(Guid id, int seats)
    {
        lock (gate)
        {
            if (seats < 1 || seats > maxSeats)
                throw new ArgumentException("Invalid seat count.");

            if (!bookings.TryGetValue(id, out var booking))
                throw new ArgumentException("Booking not found.");

            int difference = seats - booking.Seats;

            if (difference > available[booking.ResourceId])
                throw new InvalidOperationException("Insufficient capacity.");

            available[booking.ResourceId] -= difference;

            var updated = booking with { Seats = seats };
            bookings[id] = updated;

            return updated;
        }
    }
}



