using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text.Json;

namespace ServiceA;

public class WsConnection(WebSocket socket)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public WebSocket Socket { get; } = socket;
    public HashSet<string> Resources { get; } = new();
    private readonly SemaphoreSlim _sendLock = new(1, 1);

    public async Task SendAsync(object payload)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(payload, Json);
        await _sendLock.WaitAsync();
        try
        {
            if (Socket.State == WebSocketState.Open)
                await Socket.SendAsync(bytes, WebSocketMessageType.Text, true, CancellationToken.None);
        }
        finally { _sendLock.Release(); }
    }
}

public class WebSocketHub
{
    private readonly ConcurrentDictionary<Guid, WsConnection> _conns = new();

    public Guid Add(WsConnection c)
    {
        var id = Guid.NewGuid();
        _conns[id] = c;
        return id;
    }

    public void Remove(Guid id) => _conns.TryRemove(id, out _);

    public async Task PublishAsync(string resourceId, string transactionId, string eventType, int remaining)
    {
        var evt = new
        {
            type = "event",
            transactionId,
            resourceId,
            eventType,
            remainingCapacity = remaining
        };
        foreach (var c in _conns.Values)
        {
            bool subscribed;
            lock (c.Resources) subscribed = c.Resources.Contains(resourceId);
            if (!subscribed) continue;
            try { await c.SendAsync(evt); } catch { }
        }
    }
}
