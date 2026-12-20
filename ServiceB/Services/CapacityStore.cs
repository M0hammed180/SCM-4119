using System.Text.Json;
using Grpc.Core;

namespace ServiceB.Services;

public class ResourceState
{
    public string Id { get; set; } = "";
    public int Capacity { get; set; }
    public int Available { get; set; }
}

public class Reservation
{
    public string ResourceId { get; set; } = "";
    public int Credits { get; set; }
}

public class CapacityStore
{
    private readonly object _lock = new();
    private readonly Dictionary<string, ResourceState> _resources = new();
    private readonly Dictionary<string, Reservation> _reservations = new();

    public CapacityStore()
    {
        Reset();
    }

    public int Reset()
    {
        lock (_lock)
        {
            var path = Path.Combine(AppContext.BaseDirectory, "assignment-config.json");
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            _resources.Clear();
            _reservations.Clear();
            foreach (var r in doc.RootElement.GetProperty("resources").EnumerateArray())
            {
                var id = r.GetProperty("id").GetString()!;
                var cap = r.GetProperty("capacity").GetInt32();
                _resources[id] = new ResourceState { Id = id, Capacity = cap, Available = cap };
            }
            return _resources.Count;
        }
    }

    public ResourceState Get(string resourceId)
    {
        lock (_lock)
        {
            var res = Find(resourceId);
            return Snapshot(res);
        }
    }

    public ResourceState Reserve(string transactionId, string resourceId, int credits)
    {
        lock (_lock)
        {
            if (string.IsNullOrWhiteSpace(transactionId))
                throw new RpcException(new Status(StatusCode.InvalidArgument, "transaction_id is required"));
            if (credits <= 0)
                throw new RpcException(new Status(StatusCode.InvalidArgument, "credits must be greater than 0"));
            var res = Find(resourceId);
            if (_reservations.ContainsKey(transactionId))
                throw new RpcException(new Status(StatusCode.AlreadyExists, "transaction already has a reservation"));
            if (credits > res.Available)
                throw new RpcException(new Status(StatusCode.ResourceExhausted, "insufficient capacity"));

            res.Available -= credits;
            _reservations[transactionId] = new Reservation { ResourceId = resourceId, Credits = credits };
            return Snapshot(res);
        }
    }

    public ResourceState Adjust(string transactionId, int newCredits)
    {
        lock (_lock)
        {
            if (newCredits <= 0)
                throw new RpcException(new Status(StatusCode.InvalidArgument, "new_credits must be greater than 0"));
            if (!_reservations.TryGetValue(transactionId ?? "", out var reservation))
                throw new RpcException(new Status(StatusCode.NotFound, "no active reservation for this transaction"));

            var res = Find(reservation.ResourceId);
            var diff = newCredits - reservation.Credits;
            if (diff > res.Available)
                throw new RpcException(new Status(StatusCode.ResourceExhausted, "insufficient capacity"));

            res.Available -= diff;
            reservation.Credits = newCredits;
            return Snapshot(res);
        }
    }

    public ResourceState Release(string transactionId)
    {
        lock (_lock)
        {
            if (!_reservations.TryGetValue(transactionId ?? "", out var reservation))
                throw new RpcException(new Status(StatusCode.FailedPrecondition, "reservation not found or already released"));

            var res = Find(reservation.ResourceId);
            res.Available += reservation.Credits;
            _reservations.Remove(transactionId!);
            return Snapshot(res);
        }
    }

    private ResourceState Find(string resourceId)
    {
        if (string.IsNullOrWhiteSpace(resourceId) || !_resources.TryGetValue(resourceId, out var res))
            throw new RpcException(new Status(StatusCode.NotFound, "unknown resource id"));
        return res;
    }

    private static ResourceState Snapshot(ResourceState r) =>
        new() { Id = r.Id, Capacity = r.Capacity, Available = r.Available };
}
