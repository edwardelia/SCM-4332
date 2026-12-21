using Events.Rpc;
using Grpc.Core;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Shared;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Tests;

internal sealed class ServiceAFactory : WebApplicationFactory<Program>
{
    public const string SigningKey = "test-signing-key-for-assignment-4332-at-least-32-bytes";
    public readonly CapacityManager CapacityManager;
    public readonly LocalCapacityInvoker CapacityInvoker;

    public ServiceAFactory(int initialCapacity = 4352)
    {
        Environment.SetEnvironmentVariable("JWT_SIGNING_KEY", SigningKey);
        Environment.SetEnvironmentVariable("JWT_ISSUER", "scm-4332-issuer");
        Environment.SetEnvironmentVariable("JWT_AUDIENCE", "scm-4332-api");
        CapacityManager = new CapacityManager(new AssignmentConfig(
            4332,
            "Events",
            3,
            new[] { new Resource("4332-R1", initialCapacity) }
        ));
        CapacityInvoker = new LocalCapacityInvoker(CapacityManager);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<Capacity.CapacityClient>();
            services.AddSingleton(new Capacity.CapacityClient(CapacityInvoker));
        });
    }

    public static string CreateToken(
        string role = "user",
        string issuer = "scm-4332-issuer",
        string audience = "scm-4332-api",
        DateTime? expires = null,
        string? key = null)
    {
        var claims = new[]
        {
            new Claim(JwtRegisteredClaimNames.Sub, "test-subject"),
            new Claim("role", role)
        };
        var credentials = new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key ?? SigningKey)),
            SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(
            issuer,
            audience,
            claims,
            notBefore: DateTime.UtcNow.AddMinutes(-10),
            expires: expires ?? DateTime.UtcNow.AddMinutes(10),
            signingCredentials: credentials);
        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}

internal sealed class LocalCapacityInvoker(CapacityManager manager) : CallInvoker
{
    public bool FailMutations { get; set; }

    public override AsyncUnaryCall<TResponse> AsyncUnaryCall<TRequest, TResponse>(
        Method<TRequest, TResponse> method,
        string? host,
        CallOptions options,
        TRequest request)
    {
        if (FailMutations && method.Name is "Reserve" or "Adjust" or "Release")
            return Failed<TResponse>(new RpcException(new Status(StatusCode.Unavailable, "Capacity service unavailable.")));

        try
        {
            object response = method.Name switch
            {
                "Read" => Read((ResourceRequest)(object)request!),
                "Reserve" => Reserve((ChangeRequest)(object)request!),
                "Adjust" => Adjust((ChangeRequest)(object)request!),
                "Release" => Release((ChangeRequest)(object)request!),
                "Reset" => Reset(),
                _ => throw new NotSupportedException($"Unsupported RPC method: {method.Name}")
            };
            return Completed((TResponse)response);
        }
        catch (ArgumentException ex)
        {
            return Failed<TResponse>(new RpcException(new Status(StatusCode.InvalidArgument, ex.Message)));
        }
        catch (InvalidOperationException ex)
        {
            return Failed<TResponse>(new RpcException(new Status(StatusCode.FailedPrecondition, ex.Message)));
        }
        catch (RpcException ex)
        {
            return Failed<TResponse>(ex);
        }
    }

    public override TResponse BlockingUnaryCall<TRequest, TResponse>(
        Method<TRequest, TResponse> method,
        string? host,
        CallOptions options,
        TRequest request) => throw new NotSupportedException();

    public override AsyncClientStreamingCall<TRequest, TResponse> AsyncClientStreamingCall<TRequest, TResponse>(
        Method<TRequest, TResponse> method,
        string? host,
        CallOptions options) => throw new NotSupportedException();

    public override AsyncServerStreamingCall<TResponse> AsyncServerStreamingCall<TRequest, TResponse>(
        Method<TRequest, TResponse> method,
        string? host,
        CallOptions options,
        TRequest request) => throw new NotSupportedException();

    public override AsyncDuplexStreamingCall<TRequest, TResponse> AsyncDuplexStreamingCall<TRequest, TResponse>(
        Method<TRequest, TResponse> method,
        string? host,
        CallOptions options) => throw new NotSupportedException();

    private AvailabilityReply Read(ResourceRequest request) => new()
    {
        ResourceId = request.ResourceId,
        Remaining = manager.GetAvailability(request.ResourceId)
    };

    private ChangeReply Reserve(ChangeRequest request)
    {
        var booking = manager.Reserve(request.ResourceId, request.Seats, Guid.Parse(request.BookingId));
        return CreateReply(booking);
    }

    private ChangeReply Adjust(ChangeRequest request) =>
        CreateReply(manager.Update(Guid.Parse(request.BookingId), request.Seats));

    private ChangeReply Release(ChangeRequest request)
    {
        var id = Guid.Parse(request.BookingId);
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
    }

    private ResetReply Reset()
    {
        manager.Reset();
        return new ResetReply();
    }

    private ChangeReply CreateReply(Booking booking) => new()
    {
        BookingId = booking.Id.ToString(),
        ResourceId = booking.ResourceId,
        Seats = booking.Seats,
        Remaining = manager.GetAvailability(booking.ResourceId)
    };

    private static AsyncUnaryCall<TResponse> Completed<TResponse>(TResponse response) => new(
        Task.FromResult(response),
        Task.FromResult(new Metadata()),
        () => Status.DefaultSuccess,
        () => new Metadata(),
        () => { });

    private static AsyncUnaryCall<TResponse> Failed<TResponse>(RpcException exception) => new(
        Task.FromException<TResponse>(exception),
        Task.FromResult(new Metadata()),
        () => exception.Status,
        () => new Metadata(),
        () => { });
}
