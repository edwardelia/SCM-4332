using System.Net.WebSockets;
using System.Text;

var token = args.FirstOrDefault() ?? Environment.GetEnvironmentVariable("WS_TOKEN");
if (string.IsNullOrWhiteSpace(token))
    throw new InvalidOperationException("Pass a JWT argument or set WS_TOKEN.");

using var socket = new ClientWebSocket();
socket.Options.SetRequestHeader("Authorization", $"Bearer {token}");

await socket.ConnectAsync(
    new Uri("ws://localhost:5101/ws"),
    CancellationToken.None
);

Console.WriteLine("Connected to Service A.");

string subscription =
    """{"type":"subscribe","resourceId":"4332-R1"}""";

await socket.SendAsync(
    Encoding.UTF8.GetBytes(subscription).AsMemory(),
    WebSocketMessageType.Text,
    true,
    CancellationToken.None
);

Console.WriteLine("Subscription sent.");

byte[] buffer = new byte[4096];

while (socket.State == WebSocketState.Open)
{
    using var message = new MemoryStream();

    ValueWebSocketReceiveResult result;

    do
    {
        result = await socket.ReceiveAsync(
            buffer.AsMemory(),
            CancellationToken.None
        );

        if (result.MessageType == WebSocketMessageType.Close)
            return;

        message.Write(buffer, 0, result.Count);

    } while (!result.EndOfMessage);

    Console.WriteLine(
        "Received: " + Encoding.UTF8.GetString(message.ToArray())
    );
}
