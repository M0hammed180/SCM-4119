using Grpc.Core;
using ServiceB.Grpc;

namespace ServiceB.Services;

public class CapacityGrpcService : CapacityService.CapacityServiceBase
{
    private readonly CapacityStore _store;

    public CapacityGrpcService(CapacityStore store)
    {
        _store = store;
    }

    public override Task<CapacityReply> GetAvailability(GetRequest request, ServerCallContext context) =>
        Task.FromResult(ToReply(_store.Get(request.ResourceId)));

    public override Task<CapacityReply> Reserve(ReserveRequest request, ServerCallContext context) =>
        Task.FromResult(ToReply(_store.Reserve(request.TransactionId, request.ResourceId, request.Credits)));

    public override Task<CapacityReply> Adjust(AdjustRequest request, ServerCallContext context) =>
        Task.FromResult(ToReply(_store.Adjust(request.TransactionId, request.NewCredits)));

    public override Task<CapacityReply> Release(ReleaseRequest request, ServerCallContext context) =>
        Task.FromResult(ToReply(_store.Release(request.TransactionId)));

    public override Task<ResetReply> Reset(ResetRequest request, ServerCallContext context) =>
        Task.FromResult(new ResetReply { ResourcesCount = _store.Reset() });

    private static CapacityReply ToReply(ResourceState s) => new()
    {
        ResourceId = s.Id,
        Capacity = s.Capacity,
        Available = s.Available
    };
}
