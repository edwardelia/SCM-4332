using Events.Rpc;
using Grpc.Core;
using ServiceA.Services;
using Xunit;

namespace Tests;

public class GrpcFailureTests
{
    [Fact]
    public async Task CreateWhenCapacityServiceFails_DoesNotStoreBooking()
    {
        var invoker = new FailingInvoker();
        var manager = new BookingManager(new Capacity.CapacityClient(invoker), new SocketHub());

        var error = await Assert.ThrowsAsync<RpcException>(
            () => manager.Create("4332-R1", 2));

        Assert.Equal(StatusCode.Unavailable, error.StatusCode);
        Assert.NotNull(invoker.BookingId);
        Assert.Null(await manager.Get(Guid.Parse(invoker.BookingId!)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ChangeWhenCapacityServiceFails_PreservesBooking(bool cancel)
    {
        var invoker = new FailingInvoker(allowReserve: true);
        var manager = new BookingManager(new Capacity.CapacityClient(invoker), new SocketHub());
        var booking = await manager.Create("4332-R1", 2);

        var error = await Assert.ThrowsAsync<RpcException>(async () =>
        {
            if (cancel)
                await manager.Cancel(booking.Id);
            else
                await manager.Update(booking.Id, 3);
        });

        Assert.Equal(StatusCode.Unavailable, error.StatusCode);
        Assert.Equal(booking, await manager.Get(booking.Id));
    }

    private sealed class FailingInvoker(bool allowReserve = false) : CallInvoker
    {
        public string? BookingId { get; private set; }

        public override AsyncUnaryCall<TResponse> AsyncUnaryCall<TRequest, TResponse>(
            Method<TRequest, TResponse> method, string? host, CallOptions options, TRequest request)
        {
            var change = request as ChangeRequest;
            BookingId = change?.BookingId;
            if (allowReserve && method.Name == "Reserve" && change is not null)
            {
                var reply = new ChangeReply
                {
                    BookingId = change.BookingId,
                    ResourceId = change.ResourceId,
                    Seats = change.Seats,
                    Remaining = 4352 - change.Seats
                };
                return new AsyncUnaryCall<TResponse>(
                    Task.FromResult((TResponse)(object)reply),
                    Task.FromResult(new Metadata()),
                    () => Status.DefaultSuccess,
                    () => new Metadata(),
                    () => { });
            }
            throw new RpcException(new Status(StatusCode.Unavailable, "Capacity service unavailable."));
        }

        public override TResponse BlockingUnaryCall<TRequest, TResponse>(
            Method<TRequest, TResponse> method, string? host, CallOptions options, TRequest request) =>
            throw new NotSupportedException();

        public override AsyncClientStreamingCall<TRequest, TResponse> AsyncClientStreamingCall<TRequest, TResponse>(
            Method<TRequest, TResponse> method, string? host, CallOptions options) =>
            throw new NotSupportedException();

        public override AsyncServerStreamingCall<TResponse> AsyncServerStreamingCall<TRequest, TResponse>(
            Method<TRequest, TResponse> method, string? host, CallOptions options, TRequest request) =>
            throw new NotSupportedException();

        public override AsyncDuplexStreamingCall<TRequest, TResponse> AsyncDuplexStreamingCall<TRequest, TResponse>(
            Method<TRequest, TResponse> method, string? host, CallOptions options) =>
            throw new NotSupportedException();
    }
}

