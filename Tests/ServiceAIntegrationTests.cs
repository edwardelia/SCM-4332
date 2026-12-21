using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.TestHost;

namespace Tests;

public class ServiceAIntegrationTests
{
    [Fact]
    public async Task Crud_HappyPathAndUnknownBookingStatuses()
    {
        using var factory = new ServiceAFactory();
        using var client = factory.CreateClient();
        var user = ServiceAFactory.CreateToken();
        var admin = ServiceAFactory.CreateToken("admin");

        using var created = await Send(client, HttpMethod.Post, "/transactions", user,
            "{\"resourceId\":\"4332-R1\",\"seats\":2}");
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var booking = await created.Content.ReadFromJsonAsync<BookingDto>();
        Assert.NotNull(booking);

        using var read = await Send(client, HttpMethod.Get, $"/transactions/{booking!.Id}", user);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        using var update = await Send(client, HttpMethod.Put, $"/transactions/{booking.Id}", admin,
            "{\"resourceId\":\"4332-R1\",\"seats\":3}");
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        using var delete = await Send(client, HttpMethod.Delete, $"/transactions/{booking.Id}", admin);
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        using var missing = await Send(client, HttpMethod.Get, $"/transactions/{booking.Id}", user);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task AdminToken_AllowsCrud_WhileAnonymousAndUserMutationsAreRejected()
    {
        using var factory = new ServiceAFactory();
        using var client = factory.CreateClient();
        var admin = ServiceAFactory.CreateToken("admin");
        var user = ServiceAFactory.CreateToken("user");

        using var anonymous = await Send(client, HttpMethod.Post, "/transactions", null,
            "{\"resourceId\":\"4332-R1\",\"seats\":2}");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        using var created = await Send(client, HttpMethod.Post, "/transactions", admin,
            "{\"resourceId\":\"4332-R1\",\"seats\":2}");
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var booking = await created.Content.ReadFromJsonAsync<BookingDto>();
        Assert.NotNull(booking);

        using var read = await Send(client, HttpMethod.Get, $"/transactions/{booking!.Id}", user);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);

        using var userUpdate = await Send(client, HttpMethod.Put, $"/transactions/{booking.Id}", user,
            "{\"resourceId\":\"4332-R1\",\"seats\":3}");
        using var userDelete = await Send(client, HttpMethod.Delete, $"/transactions/{booking.Id}", user);
        Assert.Equal(HttpStatusCode.Forbidden, userUpdate.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, userDelete.StatusCode);

        using var update = await Send(client, HttpMethod.Put, $"/transactions/{booking.Id}", admin,
            "{\"resourceId\":\"4332-R1\",\"seats\":3}");
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        using var delete = await Send(client, HttpMethod.Delete, $"/transactions/{booking.Id}", admin);
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("garbage")]
    [InlineData("expired")]
    [InlineData("wrong-issuer")]
    [InlineData("wrong-audience")]
    [InlineData("bad-signature")]
    public async Task InvalidJwt_Is401OnRestAndWebSocketHandshake(string kind)
    {
        using var factory = new ServiceAFactory();
        using var client = factory.CreateClient();
        var token = TokenFor(kind);
        using var response = await Send(client, HttpMethod.Post, "/transactions", token,
            "{\"resourceId\":\"4332-R1\",\"seats\":1}");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);

        var socketClient = factory.Server.CreateWebSocketClient();
        if (token is not null)
            socketClient.ConfigureRequest = request => request.Headers["Authorization"] = $"Bearer {token}";
        var exception = await Assert.ThrowsAnyAsync<Exception>(
            () => socketClient.ConnectAsync(new Uri("ws://localhost/ws"), CancellationToken.None));
        Assert.Contains("401", exception.ToString());
    }

    [Theory]
    [InlineData(0, 400)]
    [InlineData(-1, 400)]
    [InlineData(1, 201)]
    [InlineData(3, 201)]
    [InlineData(4, 400)]
    public async Task Create_EnforcesSeatCountBoundaries(int seats, int expectedStatus)
    {
        using var factory = new ServiceAFactory();
        using var client = factory.CreateClient();
        var admin = ServiceAFactory.CreateToken("admin");
        using var response = await Send(client, HttpMethod.Post, "/transactions", admin,
            $"{{\"resourceId\":\"4332-R1\",\"seats\":{seats}}}");
        Assert.Equal(expectedStatus, (int)response.StatusCode);
        if (response.StatusCode == HttpStatusCode.Created)
        {
            var booking = await response.Content.ReadFromJsonAsync<BookingDto>();
            using var deleted = await Send(client, HttpMethod.Delete, $"/transactions/{booking!.Id}", admin);
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        }
    }

    [Fact]
    public async Task Create_RejectsMissingNullAndUnknownResourceIds()
    {
        using var factory = new ServiceAFactory();
        using var client = factory.CreateClient();
        var admin = ServiceAFactory.CreateToken("admin");
        using var missingBody = await Send(client, HttpMethod.Post, "/transactions", admin, "");
        using var nullResource = await Send(client, HttpMethod.Post, "/transactions", admin,
            "{\"resourceId\":null,\"seats\":1}");
        using var emptyResource = await Send(client, HttpMethod.Post, "/transactions", admin,
            "{\"resourceId\":\" \",\"seats\":1}");
        using var unknownResource = await Send(client, HttpMethod.Post, "/transactions", admin,
            "{\"resourceId\":\"unknown\",\"seats\":1}");
        Assert.Equal(HttpStatusCode.BadRequest, missingBody.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, nullResource.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, emptyResource.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, unknownResource.StatusCode);
        Assert.Contains("error", await nullResource.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Update_RejectsResourceChangeAndInsufficientCapacityWithoutChangingState()
    {
        using var factory = new ServiceAFactory(initialCapacity: 2);
        using var client = factory.CreateClient();
        var admin = ServiceAFactory.CreateToken("admin");
        using var created = await Send(client, HttpMethod.Post, "/transactions", admin,
            "{\"resourceId\":\"4332-R1\",\"seats\":1}");
        var booking = await created.Content.ReadFromJsonAsync<BookingDto>();

        using var mismatch = await Send(client, HttpMethod.Put, $"/transactions/{booking!.Id}", admin,
            "{\"resourceId\":\"4332-R2\",\"seats\":2}");
        using var insufficient = await Send(client, HttpMethod.Put, $"/transactions/{booking.Id}", admin,
            "{\"resourceId\":\"4332-R1\",\"seats\":3}");
        using var current = await Send(client, HttpMethod.Get, $"/transactions/{booking.Id}", admin);
        var updated = await current.Content.ReadFromJsonAsync<BookingDto>();

        Assert.Equal(HttpStatusCode.BadRequest, mismatch.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, insufficient.StatusCode);
        Assert.Equal(1, updated!.Seats);
        Assert.Equal(1, factory.CapacityManager.GetAvailability("4332-R1"));
    }

    [Fact]
    public async Task InsufficientCapacityOnCreate_Returns409AndPreservesCapacity()
    {
        using var factory = new ServiceAFactory(initialCapacity: 2);
        using var client = factory.CreateClient();
        var admin = ServiceAFactory.CreateToken("admin");
        using var reserved = await Send(client, HttpMethod.Post, "/transactions", admin,
            "{\"resourceId\":\"4332-R1\",\"seats\":2}");
        using var rejected = await Send(client, HttpMethod.Post, "/transactions", admin,
            "{\"resourceId\":\"4332-R1\",\"seats\":1}");
        Assert.Equal(HttpStatusCode.Conflict, rejected.StatusCode);
        Assert.Equal(0, factory.CapacityManager.GetAvailability("4332-R1"));
    }

    [Fact]
    public async Task GrpcUnavailableOnMutations_Returns503AndPreservesBookingAndCapacity()
    {
        using var factory = new ServiceAFactory(initialCapacity: 10);
        using var client = factory.CreateClient();
        var admin = ServiceAFactory.CreateToken("admin");
        using var created = await Send(client, HttpMethod.Post, "/transactions", admin,
            "{\"resourceId\":\"4332-R1\",\"seats\":2}");
        var booking = await created.Content.ReadFromJsonAsync<BookingDto>();
        factory.CapacityInvoker.FailMutations = true;

        using var failedCreate = await Send(client, HttpMethod.Post, "/transactions", admin,
            "{\"resourceId\":\"4332-R1\",\"seats\":1}");
        using var failedUpdate = await Send(client, HttpMethod.Put, $"/transactions/{booking!.Id}", admin,
            "{\"resourceId\":\"4332-R1\",\"seats\":3}");
        using var failedDelete = await Send(client, HttpMethod.Delete, $"/transactions/{booking.Id}", admin);
        using var current = await Send(client, HttpMethod.Get, $"/transactions/{booking.Id}", admin);
        var unchanged = await current.Content.ReadFromJsonAsync<BookingDto>();

        Assert.Equal(HttpStatusCode.ServiceUnavailable, failedCreate.StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, failedUpdate.StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, failedDelete.StatusCode);
        Assert.Equal(2, unchanged!.Seats);
        Assert.Equal(8, factory.CapacityManager.GetAvailability("4332-R1"));
    }

    [Fact]
    public async Task Delete_WhenCapacityLedgerNoLongerHasBooking_IsNotBadRequest()
    {
        using var factory = new ServiceAFactory();
        using var client = factory.CreateClient();
        var admin = ServiceAFactory.CreateToken("admin");
        using var created = await Send(client, HttpMethod.Post, "/transactions", admin,
            "{\"resourceId\":\"4332-R1\",\"seats\":2}");
        var booking = await created.Content.ReadFromJsonAsync<BookingDto>();
        factory.CapacityManager.Reset();
        using var response = await Send(client, HttpMethod.Delete, $"/transactions/{booking!.Id}", admin);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task SoapAvailabilityReflectsRestBookingAndUnknownResourceFaults()
    {
        using var factory = new ServiceAFactory();
        using var client = factory.CreateClient();
        var admin = ServiceAFactory.CreateToken("admin");
        using var created = await Send(client, HttpMethod.Post, "/transactions", admin,
            "{\"resourceId\":\"4332-R1\",\"seats\":2}");
        var booking = await created.Content.ReadFromJsonAsync<BookingDto>();

        using var valid = await SendSoap(client, "4332-R1");
        var validXml = await valid.Content.ReadAsStringAsync();
        using var fault = await SendSoap(client, "unknown");
        var faultXml = await fault.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, valid.StatusCode);
        Assert.Contains("4350", validXml);
        Assert.Equal(HttpStatusCode.InternalServerError, fault.StatusCode);
        Assert.Contains("Fault", faultXml);
        using var deleted = await Send(client, HttpMethod.Delete, $"/transactions/{booking!.Id}", admin);
    }

    [Fact]
    public async Task WebSocket_SubscriptionValidationAndLifecycleEventsShareConnection()
    {
        using var factory = new ServiceAFactory();
        using var client = factory.CreateClient();
        var admin = ServiceAFactory.CreateToken("admin");
        using var socket = await ConnectSocket(factory, admin);
        await SendSocket(socket, "{\"type\":\"invalid\",\"resourceId\":\"4332-R1\"}");
        using (var validation = await ReceiveSocket(socket))
        {
            Assert.Equal("error", validation.RootElement.GetProperty("type").GetString());
        }

        await SendSocket(socket, "{\"type\":\"subscribe\",\"resourceId\":\"4332-R1\"}");
        using (var ack = await ReceiveSocket(socket))
        {
            Assert.Equal("subscribed", ack.RootElement.GetProperty("type").GetString());
        }

        using var created = await Send(client, HttpMethod.Post, "/transactions", admin,
            "{\"resourceId\":\"4332-R1\",\"seats\":2}");
        var booking = await created.Content.ReadFromJsonAsync<BookingDto>();
        await AssertBookingEvent(socket, "created", booking!.Id, 4350);
        using var updated = await Send(client, HttpMethod.Put, $"/transactions/{booking.Id}", admin,
            "{\"resourceId\":\"4332-R1\",\"seats\":3}");
        await AssertBookingEvent(socket, "updated", booking.Id, 4349);
        using var deleted = await Send(client, HttpMethod.Delete, $"/transactions/{booking.Id}", admin);
        await AssertBookingEvent(socket, "cancelled", booking.Id, 4352);
    }

    [Fact]
    public async Task AdminReset_RestoresBothServicesAndNotifiesWithoutClosingSocket()
    {
        using var factory = new ServiceAFactory();
        using var client = factory.CreateClient();
        var admin = ServiceAFactory.CreateToken("admin");
        using var created = await Send(client, HttpMethod.Post, "/transactions", admin,
            "{\"resourceId\":\"4332-R1\",\"seats\":2}");
        var booking = await created.Content.ReadFromJsonAsync<BookingDto>();
        using var socket = await ConnectSocket(factory, admin);
        await SendSocket(socket, "{\"type\":\"subscribe\",\"resourceId\":\"4332-R1\"}");
        using (var ack = await ReceiveSocket(socket)) { Assert.Equal("subscribed", ack.RootElement.GetProperty("type").GetString()); }

        using var reset = await Send(client, HttpMethod.Post, "/admin/reset", admin);
        using var resetEvent = await ReceiveSocket(socket);
        using var missing = await Send(client, HttpMethod.Get, $"/transactions/{booking!.Id}", admin);
        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);
        Assert.Equal("reset", resetEvent.RootElement.GetProperty("eventType").GetString());
        Assert.Equal(4352, resetEvent.RootElement.GetProperty("remainingCapacity").GetInt32());
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal(WebSocketState.Open, socket.State);
    }

    [Fact]
    public async Task UserCannotResetAndAdminCanReset()
    {
        using var factory = new ServiceAFactory();
        using var client = factory.CreateClient();
        using var userResponse = await Send(client, HttpMethod.Post, "/admin/reset", ServiceAFactory.CreateToken());
        using var adminResponse = await Send(client, HttpMethod.Post, "/admin/reset", ServiceAFactory.CreateToken("admin"));
        Assert.Equal(HttpStatusCode.Forbidden, userResponse.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, adminResponse.StatusCode);
    }

    private static string? TokenFor(string kind) => kind switch
    {
        "missing" => null,
        "garbage" => "not-a-jwt",
        "expired" => ServiceAFactory.CreateToken(expires: DateTime.UtcNow.AddMinutes(-1)),
        "wrong-issuer" => ServiceAFactory.CreateToken(issuer: "wrong-issuer"),
        "wrong-audience" => ServiceAFactory.CreateToken(audience: "wrong-audience"),
        "bad-signature" => ServiceAFactory.CreateToken(key: "different-test-signing-key-at-least-32-bytes"),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    private static async Task<HttpResponseMessage> Send(
        HttpClient client,
        HttpMethod method,
        string path,
        string? token,
        string? body = null)
    {
        var request = new HttpRequestMessage(method, path);
        if (token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null)
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        return await client.SendAsync(request);
    }

    private static async Task<HttpResponseMessage> SendSoap(HttpClient client, string resourceId)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/Availability.svc");
        request.Headers.TryAddWithoutValidation("SOAPAction", "\"urn:scm:events/IAvailability/GetAvailability\"");
        request.Content = new StringContent($"""
            <soap:Envelope xmlns:soap="http://schemas.xmlsoap.org/soap/envelope/">
              <soap:Body><GetAvailability xmlns="urn:scm:events"><resourceId>{resourceId}</resourceId></GetAvailability></soap:Body>
            </soap:Envelope>
            """, Encoding.UTF8, "text/xml");
        return await client.SendAsync(request);
    }

    private static async Task<WebSocket> ConnectSocket(ServiceAFactory factory, string token)
    {
        var socketClient = factory.Server.CreateWebSocketClient();
        socketClient.ConfigureRequest = request => request.Headers["Authorization"] = $"Bearer {token}";
        return await socketClient.ConnectAsync(new Uri("ws://localhost/ws"), CancellationToken.None);
    }

    private static Task SendSocket(WebSocket socket, string message) =>
        socket.SendAsync(Encoding.UTF8.GetBytes(message), WebSocketMessageType.Text, true, CancellationToken.None);

    private static async Task<JsonDocument> ReceiveSocket(WebSocket socket)
    {
        var buffer = new byte[4096];
        using var stream = new MemoryStream();
        WebSocketReceiveResult result;
        do
        {
            result = await socket.ReceiveAsync(buffer, CancellationToken.None);
            if (result.MessageType == WebSocketMessageType.Close)
                throw new InvalidOperationException("Socket closed before expected message.");
            stream.Write(buffer, 0, result.Count);
        } while (!result.EndOfMessage);
        return JsonDocument.Parse(stream.ToArray());
    }

    private static async Task AssertBookingEvent(WebSocket socket, string type, Guid id, int remaining)
    {
        using var document = await ReceiveSocket(socket);
        var root = document.RootElement;
        Assert.Equal(id.ToString(), root.GetProperty("transactionId").GetString());
        Assert.Equal("4332-R1", root.GetProperty("resourceId").GetString());
        Assert.Equal(type, root.GetProperty("eventType").GetString());
        Assert.Equal(remaining, root.GetProperty("remainingCapacity").GetInt32());
    }

    private sealed record BookingDto(Guid Id, string ResourceId, int Seats);
}
