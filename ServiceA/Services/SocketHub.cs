using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text.Json;
using Events.Rpc;
using Grpc.Core;

namespace ServiceA.Services;

public class SocketConnection(WebSocket socket)
{
    public WebSocket Socket { get; } = socket;

    public ConcurrentDictionary<string, byte> Resources { get; } = new();

    private readonly SemaphoreSlim sendLock = new(1);

    public async Task SendAsync(object message)
    {
        byte[] data = JsonSerializer.SerializeToUtf8Bytes(
            message,
            new JsonSerializerOptions(JsonSerializerDefaults.Web)
        );

        await sendLock.WaitAsync();

        try
        {
            if (Socket.State == WebSocketState.Open)
            {
                await Socket.SendAsync(
                    data.AsMemory(),
                    WebSocketMessageType.Text,
                    true,
                    CancellationToken.None
                );
            }
        }
        catch (WebSocketException)
        {
            // The client may have disconnected.
        }
        finally
        {
            sendLock.Release();
        }
    }
}

public class SocketHub
{
    private readonly ConcurrentDictionary<Guid, SocketConnection> clients = new();

    public SocketConnection Add(WebSocket socket, out Guid id)
    {
        id = Guid.NewGuid();

        var connection = new SocketConnection(socket);
        clients[id] = connection;

        return connection;
    }

    public void Remove(Guid id)
    {
        clients.TryRemove(id, out _);
    }

    public async Task PublishAsync(string resourceId, object message)
    {
        foreach (var connection in clients.Values)
        {
            if (connection.Resources.ContainsKey(resourceId))
            {
                await connection.SendAsync(message);
            }
        }
    }

    public async Task PublishResetAsync(Capacity.CapacityClient client)
    {
        foreach (var connection in clients.Values)
        {
            foreach (var resourceId in connection.Resources.Keys.ToArray())
            {
                try
                {
                    var availability = await client.ReadAsync(new ResourceRequest
                    {
                        ResourceId = resourceId
                    });
                    await connection.SendAsync(new
                    {
                        transactionId = (Guid?)null,
                        resourceId,
                        eventType = "reset",
                        remainingCapacity = availability.Remaining
                    });
                }
                catch (RpcException)
                {
                }
            }
        }
    }
}
