using CoreWCF.Configuration;
using CoreWCF.Description;
using ServiceA.Soap;

using Events.Rpc;
using Grpc.Core;
using Grpc.Net.Client;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using ServiceA.Services;
using System.Text;
using System.Text.Json;

var builder = WebApplication.CreateBuilder(args);

var signingKey = Environment.GetEnvironmentVariable("JWT_SIGNING_KEY");
if (string.IsNullOrEmpty(signingKey) || Encoding.UTF8.GetByteCount(signingKey) < 32)
    throw new InvalidOperationException("JWT_SIGNING_KEY must be set and contain at least 32 bytes.");

var issuer = Environment.GetEnvironmentVariable("JWT_ISSUER") ?? "scm-4332-issuer";
var audience = Environment.GetEnvironmentVariable("JWT_AUDIENCE") ?? "scm-4332-api";
var signingKeyBytes = Encoding.UTF8.GetBytes(signingKey);

builder.WebHost.UseUrls(Environment.GetEnvironmentVariable("APP_URL") ?? "http://localhost:5101");

builder.Services.AddSingleton(
    GrpcChannel.ForAddress(Environment.GetEnvironmentVariable("CAPACITY_ADDRESS") ?? "http://localhost:5102")
);

builder.Services.AddSingleton(sp =>
    new Capacity.CapacityClient(
        sp.GetRequiredService<GrpcChannel>()
    )
);

builder.Services.AddSingleton<SocketHub>();
builder.Services.AddSingleton<BookingManager>();

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(signingKeyBytes),
            ValidateIssuer = true,
            ValidIssuer = issuer,
            ValidateAudience = true,
            ValidAudience = audience,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromSeconds(30),
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            RoleClaimType = "role"
        };
    });
builder.Services.AddAuthorization(options =>
    options.AddPolicy("Admin", policy => policy.RequireRole("admin")));

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.OperationFilter<ServiceA.Documentation.BookingExamplesOperationFilter>();
    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "JWT bearer token"
    });
    options.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        [new OpenApiSecurityScheme
        {
            Reference = new OpenApiReference
            {
                Type = ReferenceType.SecurityScheme,
                Id = "Bearer"
            }
        }] = Array.Empty<string>()
    });
});

builder.Services.AddServiceModelServices();
builder.Services.AddServiceModelMetadata();
builder.Services.AddSingleton<AvailabilityService>();

var app = builder.Build();

app.UseSwagger();
app.UseSwaggerUI();
app.UseAuthentication();
app.UseAuthorization();

app.MapPost("/transactions",
    async (HttpRequest request, BookingManager manager) =>
    {
        var (input, error) = await ReadBookingInput(request, requireResourceId: true);
        if (error is not null)
            return error;

        return await Handle(async () =>
        {
            var booking = await manager.Create(input!.ResourceId!, input.Seats);
            return Results.Created($"/transactions/{booking.Id}", booking);
        });
    }
).Accepts<BookingInput>("application/json").RequireAuthorization();

app.MapGet("/transactions/{id:guid}",
    async (Guid id, BookingManager manager) =>
    {
        var booking = await manager.Get(id);

        return booking is null
            ? Results.NotFound()
            : Results.Ok(booking);
    }
).RequireAuthorization();

app.MapPut("/transactions/{id:guid}",
    async (Guid id, HttpRequest request, BookingManager manager) =>
    {
        var (input, error) = await ReadBookingInput(request, requireResourceId: false);
        if (error is not null)
            return error;

        var booking = await manager.Get(id);
        if (booking is null)
            return Results.NotFound();

        if (input!.ResourceId is not null &&
            !string.Equals(input.ResourceId, booking.ResourceId, StringComparison.Ordinal))
            return Results.BadRequest(new { error = "A booking cannot change its resource." });

        return await Handle(async () =>
            Results.Ok(await manager.Update(id, input.Seats))
        );
    }
).Accepts<BookingInput>("application/json").RequireAuthorization("Admin");

app.MapDelete("/transactions/{id:guid}",
    async (Guid id, BookingManager manager) =>
        await Handle(async () =>
        {
            await manager.Cancel(id);
            return Results.NoContent();
        })
    ).RequireAuthorization("Admin");

    app.MapPost("/admin/reset",
        async (BookingManager manager) =>
        {
            await manager.Reset();
            return Results.NoContent();
        }
    ).RequireAuthorization("Admin");

app.UseServiceModel(services =>
{
    services.AddService<AvailabilityService>();

    services.AddServiceEndpoint<AvailabilityService, IAvailability>(
        new CoreWCF.BasicHttpBinding(),
        "/Availability.svc"
    );
});

app.Services.GetRequiredService<ServiceMetadataBehavior>()
    .HttpGetEnabled = true;

app.UseWebSockets();
app.MapGet("/ws", SocketEndpoints.Handle).RequireAuthorization();

app.Run();

static async Task<IResult> Handle(Func<Task<IResult>> action)
{
    try
    {
        return await action();
    }
    catch (KeyNotFoundException)
    {
        return Results.NotFound();
    }
    catch (RpcException ex) when (ex.StatusCode == StatusCode.InvalidArgument)
    {
        return Results.BadRequest(new { error = ex.Status.Detail });
    }
    catch (RpcException ex) when (ex.StatusCode == StatusCode.FailedPrecondition)
    {
        return Results.Conflict(new { error = ex.Status.Detail });
    }
    catch (RpcException ex) when (ex.StatusCode == StatusCode.NotFound)
    {
        return Results.NotFound(new { error = ex.Status.Detail });
    }
    catch (RpcException)
    {
        return Results.StatusCode(503);
    }
}

static async Task<(BookingInput? Input, IResult? Error)> ReadBookingInput(
    HttpRequest request,
    bool requireResourceId)
{
    BookingInput? input;
    try
    {
        input = await JsonSerializer.DeserializeAsync<BookingInput>(
            request.Body,
            new JsonSerializerOptions(JsonSerializerDefaults.Web),
            request.HttpContext.RequestAborted);
    }
    catch (JsonException)
    {
        return (null, Results.BadRequest(new { error = "Request body must be valid JSON." }));
    }

    if (input is null)
        return (null, Results.BadRequest(new { error = "Request body is required." }));

    if (requireResourceId && string.IsNullOrWhiteSpace(input.ResourceId))
        return (null, Results.BadRequest(new { error = "resourceId is required." }));

    if (!requireResourceId && input.ResourceId is not null && string.IsNullOrWhiteSpace(input.ResourceId))
        return (null, Results.BadRequest(new { error = "resourceId cannot be empty." }));

    if (input.Seats is < 1 or > 3)
        return (null, Results.BadRequest(new { error = "seats must be between 1 and 3." }));

    return (input, null);
}

public record BookingInput(string? ResourceId, int Seats);

public partial class Program { }






