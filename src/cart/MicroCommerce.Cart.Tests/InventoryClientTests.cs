using Grpc.Core;
using MicroCommerce.Carts.Domain;
using MicroCommerce.Contracts.Inventory.V1;
using Microsoft.Extensions.Logging.Abstractions;

namespace MicroCommerce.Carts.Tests;

/// <summary>What the answers of Inventory mean for a Cart.</summary>
public class InventoryClientTests
{
    private readonly InventoryService.InventoryServiceClient _inventory = Substitute.For<InventoryService.InventoryServiceClient>();

    [Fact]
    public async Task Availability_comes_by_id()
    {
        var (mug, bowl) = (ProductId.New(), ProductId.New());
        var answer = new GetAvailabilityResponse
        {
            Products =
            {
                new ProductAvailability { ProductId = mug.Value.ToString(), Availability = 3 },
                new ProductAvailability { ProductId = bowl.Value.ToString(), Availability = 0 },
            },
        };

        var available = await GetAsync(Task.FromResult(answer), mug, bowl);

        available.ShouldBe(new Dictionary<ProductId, int> { [mug] = 3, [bowl] = 0 }, ignoreOrder: true);
    }

    [Fact]
    public async Task An_empty_cart_asks_nothing()
    {
        (await GetAsync(Failed(StatusCode.Unavailable))).ShouldNotBeNull().ShouldBeEmpty();
        _inventory.ReceivedCalls().ShouldBeEmpty();
    }

    [Theory]
    [InlineData(StatusCode.Unavailable)]
    [InlineData(StatusCode.DeadlineExceeded)]
    public async Task No_answer_means_that_nobody_knows(StatusCode code) => (await GetAsync(Failed(code), ProductId.New())).ShouldBeNull();

    [Fact]
    public async Task Any_other_failure_is_a_mistake_of_ours() =>
        (await Should.ThrowAsync<RpcException>(() => GetAsync(Failed(StatusCode.Unauthenticated), ProductId.New()))).StatusCode.ShouldBe(StatusCode.Unauthenticated);

    private static Task<GetAvailabilityResponse> Failed(StatusCode code) =>
        Task.FromException<GetAvailabilityResponse>(new RpcException(new Status(code, "")));

    private async Task<IReadOnlyDictionary<ProductId, int>?> GetAsync(Task<GetAvailabilityResponse> answer, params ProductId[] ids)
    {
        _inventory.GetAvailabilityAsync(Arg.Any<GetAvailabilityRequest>(), deadline: Arg.Any<DateTime?>(), cancellationToken: Arg.Any<CancellationToken>())
            .ReturnsForAnyArgs(new AsyncUnaryCall<GetAvailabilityResponse>(answer, Task.FromResult(new Metadata()), () => Status.DefaultSuccess, () => [], () => { }));
        _inventory.ClearReceivedCalls();
        return await new GrpcInventoryClient(_inventory, TimeProvider.System, NullLogger<GrpcInventoryClient>.Instance)
            .GetAvailabilityAsync(ids, TestContext.Current.CancellationToken);
    }
}
