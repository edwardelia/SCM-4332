namespace Shared;

public record Resource(string Id, int Capacity);

public record Booking(Guid Id, string ResourceId, int Seats);

public record AssignmentConfig(
    int AssignmentNumber,
    string Project,
    int MaxSeatsPerBooking,
    Resource[] Resources
);
