using Events.Rpc;
using Grpc.Core;
using Shared;

namespace ServiceB.Services;

public class CapacityService : Capacity.CapacityBase
{
    private readonly CapacityManager manager;

    public CapacityService(CapacityManager manager)
    {
        this.manager = manager;
    }

    private static Guid ParseId(string value)
    {
        if (!Guid.TryParse(value, out var id) || id == Guid.Empty)
            throw new ArgumentException("Invalid booking ID.");

        return id;
    }

    private static Task<T> Execute<T>(Func<T> operation)
    {
        try
        {
            return Task.FromResult(operation());
        }
        catch (ArgumentException ex)
        {
            throw new RpcException(
                new Status(StatusCode.InvalidArgument, ex.Message)
            );
        }
        catch (InvalidOperationException ex)
        {
            throw new RpcException(
                new Status(StatusCode.FailedPrecondition, ex.Message)
            );
        }
    }

    public override Task<AvailabilityReply> Read(
        ResourceRequest request,
        ServerCallContext context)
    {
        return Execute(() => new AvailabilityReply
        {
            ResourceId = request.ResourceId,
            Remaining = manager.GetAvailability(request.ResourceId)
        });
    }

    private ChangeReply CreateReply(Booking booking)
    {
        return new ChangeReply
        {
            BookingId = booking.Id.ToString(),
            ResourceId = booking.ResourceId,
            Seats = booking.Seats,
            Remaining = manager.GetAvailability(booking.ResourceId)
        };
    }

    public override Task<ChangeReply> Reserve(
        ChangeRequest request,
        ServerCallContext context)
    {
        return Execute(() =>
        {
            var booking = manager.Reserve(
                request.ResourceId,
                request.Seats,
                ParseId(request.BookingId)
            );

            return CreateReply(booking);
        });
    }

    public override Task<ChangeReply> Adjust(
        ChangeRequest request,
        ServerCallContext context)
    {
        return Execute(() =>
        {
            var booking = manager.Update(
                ParseId(request.BookingId),
                request.Seats
            );

            return CreateReply(booking);
        });
    }

    public override Task<ChangeReply> Release(
        ChangeRequest request,
        ServerCallContext context)
    {
        return Execute(() =>
        {
            var id = ParseId(request.BookingId);
            Booking booking;
            try
            {
                booking = manager.GetBooking(id);
                manager.Release(id);
            }
            catch (ArgumentException ex)
            {
                throw new RpcException(new Status(StatusCode.NotFound, ex.Message));
            }

            return CreateReply(booking);
        });
    }

    public override Task<ResetReply> Reset(
        ResetRequest request,
        ServerCallContext context)
    {
        manager.Reset();
        return Task.FromResult(new ResetReply());
    }
}
