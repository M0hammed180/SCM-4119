using Grpc.Core;
using ServiceB.Grpc;

namespace ServiceA;

public class RentalService(CapacityService.CapacityServiceClient capacity)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Dictionary<string, Rental> _rentals = new();
    private int _next = 1;

    private static DateTime Deadline() => DateTime.UtcNow.AddSeconds(3);

    private static void Validate(RentalRequest r, bool needResource)
    {
        if (needResource && string.IsNullOrWhiteSpace(r.ResourceId))
            throw new RuleException(400, "resourceId is required");
        if (string.IsNullOrWhiteSpace(r.CustomerName))
            throw new RuleException(400, "customerName is required");
        if (r.Quantity < 1)
            throw new RuleException(400, "quantity must be at least 1");
        if (r.Days < 1 || r.Days > 4)
            throw new RuleException(400, "days must be from 1 to 4");
    }

    private static RuleException Map(RpcException ex) => ex.StatusCode switch
    {
        StatusCode.InvalidArgument => new RuleException(400, ex.Status.Detail),
        StatusCode.NotFound => new RuleException(404, ex.Status.Detail),
        StatusCode.ResourceExhausted => new RuleException(409, "insufficient capacity"),
        StatusCode.FailedPrecondition or StatusCode.AlreadyExists => new RuleException(409, ex.Status.Detail),
        _ => new RuleException(503, "capacity service unavailable")
    };

    public Rental? Get(string id)
    {
        lock (_rentals) return _rentals.TryGetValue(id, out var r) ? r : null;
    }

    public async Task<RentalResult> CreateAsync(RentalRequest req)
    {
        Validate(req, true);
        await _gate.WaitAsync();
        try
        {
            var id = _next.ToString();
            var credits = req.Quantity * req.Days;
            CapacityReply reply;
            try
            {
                reply = await capacity.ReserveAsync(
                    new ReserveRequest { TransactionId = id, ResourceId = req.ResourceId, Credits = credits },
                    deadline: Deadline());
            }
            catch (RpcException ex) { throw Map(ex); }

            var rental = new Rental
            {
                Id = id, ResourceId = req.ResourceId!, CustomerName = req.CustomerName!,
                Quantity = req.Quantity, Days = req.Days, Credits = credits, Status = "Active"
            };
            lock (_rentals) _rentals[id] = rental;
            _next++;
            return new RentalResult(rental, reply.Available);
        }
        finally { _gate.Release(); }
    }

    public async Task<RentalResult> UpdateAsync(string id, RentalRequest req)
    {
        Validate(req, false);
        await _gate.WaitAsync();
        try
        {
            var rental = Get(id) ?? throw new RuleException(404, "rental not found");
            if (rental.Status != "Active") throw new RuleException(409, "rental is cancelled");
            if (!string.IsNullOrWhiteSpace(req.ResourceId) && req.ResourceId != rental.ResourceId)
                throw new RuleException(400, "resource cannot be changed");

            var credits = req.Quantity * req.Days;
            CapacityReply reply;
            try
            {
                reply = await capacity.AdjustAsync(
                    new AdjustRequest { TransactionId = id, NewCredits = credits },
                    deadline: Deadline());
            }
            catch (RpcException ex) { throw Map(ex); }

            rental.CustomerName = req.CustomerName!;
            rental.Quantity = req.Quantity;
            rental.Days = req.Days;
            rental.Credits = credits;
            return new RentalResult(rental, reply.Available);
        }
        finally { _gate.Release(); }
    }

    public async Task<RentalResult> CancelAsync(string id)
    {
        await _gate.WaitAsync();
        try
        {
            var rental = Get(id) ?? throw new RuleException(404, "rental not found");
            if (rental.Status != "Active") throw new RuleException(409, "rental already cancelled");
            CapacityReply reply;
            try
            {
                reply = await capacity.ReleaseAsync(
                    new ReleaseRequest { TransactionId = id }, deadline: Deadline());
            }
            catch (RpcException ex) { throw Map(ex); }

            rental.Status = "Cancelled";
            return new RentalResult(rental, reply.Available);
        }
        finally { _gate.Release(); }
    }

    public async Task<CapacityReply> GetAvailabilityAsync(string resourceId)
    {
        try
        {
            return await capacity.GetAvailabilityAsync(
                new GetRequest { ResourceId = resourceId }, deadline: Deadline());
        }
        catch (RpcException ex) { throw Map(ex); }
    }

    public async Task ResetAsync()
    {
        await _gate.WaitAsync();
        try
        {
            try { await capacity.ResetAsync(new ResetRequest(), deadline: Deadline()); }
            catch (RpcException ex) { throw Map(ex); }
            lock (_rentals) _rentals.Clear();
            _next = 1;
        }
        finally { _gate.Release(); }
    }
}
