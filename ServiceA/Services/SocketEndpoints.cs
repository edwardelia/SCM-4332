using Events.Rpc;
using Grpc.Core;
using System.Net.WebSockets;
using System.Text.Json;

namespace ServiceA.Services;

public record SubscriptionRequest(string Type, string ResourceId);

public static class SocketEndpoints
{
    public static async Task Handle(
        HttpContext context,
        SocketHub hub,
        Capacity.CapacityClient client)
    {
        if (!context.WebSockets.IsWebSocketRequest)
        {
            context.Response.StatusCode = 400;
            return;
        }

        using var socket =
            await context.WebSockets.AcceptWebSocketAsync();

        var connection = hub.Add(socket, out var id);

        try
        {
            var buffer = new byte[4096];

            while (socket.State == WebSocketState.Open)
            {
                using var message = new MemoryStream();
                WebSocketReceiveResult part;

                do
                {
                    part = await socket.ReceiveAsync(
                        buffer,
                        context.RequestAborted
                    );

                    if (part.MessageType == WebSocketMessageType.Close)
                    {
                        await socket.CloseOutputAsync(
                            WebSocketCloseStatus.NormalClosure,
                            "Closed",
                            CancellationToken.None
                        );

                        return;
                    }

                    message.Write(buffer, 0, part.Count);

                    if (message.Length > 4096)
                        return;

                } while (!part.EndOfMessage);

                try
                {
                    var request =
                        JsonSerializer.Deserialize<SubscriptionRequest>(
                            message.ToArray(),
                            new JsonSerializerOptions(
                                JsonSerializerDefaults.Web
                            )
                        );

                    if (request?.Type != "subscribe" ||
                        string.IsNullOrWhiteSpace(request.ResourceId))
                    {
                        throw new JsonException();
                    }

                    await client.ReadAsync(new ResourceRequest
                    {
                        ResourceId = request.ResourceId
                    });

                    connection.Resources.TryAdd(request.ResourceId, 0);

                    await connection.SendAsync(new
                    {
                        type = "subscribed",
                        resourceId = request.ResourceId
                    });
                }
                catch (Exception ex)
                    when (ex is JsonException or RpcException)
                {
                    await connection.SendAsync(new
                    {
                        type = "error",
                        message = "Invalid subscription or resource."
                    });
                }
            }
        }
        catch (WebSocketException)
        {
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            hub.Remove(id);
        }
    }
}
