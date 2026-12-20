using System.Net.WebSockets;
using System.Text;

var token = Environment.GetEnvironmentVariable("TOKEN");
var resource = args.Length > 0 ? args[0] : "4119-R1";
var url = Environment.GetEnvironmentVariable("WS_URL") ?? "ws://localhost:5001/ws";

using var ws = new ClientWebSocket();
if (!string.IsNullOrEmpty(token))
    ws.Options.SetRequestHeader("Authorization", $"Bearer {token}");

try
{
    await ws.ConnectAsync(new Uri(url), CancellationToken.None);
}
catch (Exception ex)
{
    Console.WriteLine("connection failed: " + ex.Message);
    return;
}

Console.WriteLine("connected");
var sub = Encoding.UTF8.GetBytes($"{{\"action\":\"subscribe\",\"resourceId\":\"{resource}\"}}");
await ws.SendAsync(sub, WebSocketMessageType.Text, true, CancellationToken.None);

var buf = new byte[4096];
while (ws.State == WebSocketState.Open)
{
    var r = await ws.ReceiveAsync(buf, CancellationToken.None);
    if (r.MessageType == WebSocketMessageType.Close) break;
    Console.WriteLine("<- " + Encoding.UTF8.GetString(buf, 0, r.Count));
}
Console.WriteLine("closed");
