using Grpc.Core;

namespace MicroCommerce.ApiService.Infrastructure;

public static class GrpcRequests
{
    /// <summary>Reads an ID out of a request. One that is no UUID is the caller's mistake, and says which field it was.</summary>
    public static Guid ReadId(string value, string field) =>
        Guid.TryParse(value, out var id) && id != Guid.Empty ? id : throw Invalid($"{field} must be a UUID.");

    public static RpcException Invalid(string detail) => new(new Status(StatusCode.InvalidArgument, detail));
}
