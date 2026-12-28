using Grpc.Core;
using MicroCommerce.ApiService.Features.Buying.Catalog;
using MicroCommerce.Contracts.Catalog.V1;
using MicroCommerce.Domain.SharedKernel;

namespace MicroCommerce.UnitTests.Features.Buying;

/// <summary>What the answers of Catalog mean for a Cart.</summary>
public class GrpcCatalogClientTests
{
    private readonly CatalogService.CatalogServiceClient _catalog = Substitute.For<CatalogService.CatalogServiceClient>();

    [Fact]
    public async Task Products_come_by_id_and_those_that_buyers_cannot_see_are_absent()
    {
        var (mug, bowl, draft, cover) = (ProductId.New(), ProductId.New(), ProductId.New(), Guid.NewGuid());
        var answer = new GetProductsResponse
        {
            Products =
            {
                new Product { Id = mug.Value.ToString(), Name = "Mug", Price = 1_000, CoverImageId = cover.ToString() },
                new Product { Id = bowl.Value.ToString(), Name = "Bowl", Price = 2_000 },
            },
        };

        var products = await GetAsync(Task.FromResult(answer), mug, bowl, draft);

        products.Keys.ShouldBe([mug, bowl], ignoreOrder: true);
        products[mug].ShouldBe(new CatalogProduct(mug, "Mug", Money.From(1_000), ProductImageId.From(cover)));
        products[bowl].CoverImageId.ShouldBeNull();
    }

    [Fact]
    public async Task An_empty_cart_asks_nothing()
    {
        (await GetAsync(Failed(StatusCode.Unavailable))).ShouldBeEmpty();
        _catalog.ReceivedCalls().ShouldBeEmpty();
    }

    [Theory]
    [InlineData(StatusCode.Unavailable)]
    [InlineData(StatusCode.DeadlineExceeded)]
    public async Task No_answer_means_that_catalog_is_away(StatusCode code) =>
        await Should.ThrowAsync<CatalogUnavailableException>(() => GetAsync(Failed(code), ProductId.New()));

    [Fact]
    public async Task Any_other_failure_is_a_mistake_of_ours() =>
        (await Should.ThrowAsync<RpcException>(() => GetAsync(Failed(StatusCode.Unauthenticated), ProductId.New()))).StatusCode.ShouldBe(StatusCode.Unauthenticated);

    private static Task<GetProductsResponse> Failed(StatusCode code) =>
        Task.FromException<GetProductsResponse>(new RpcException(new Status(code, "")));

    private async Task<IReadOnlyDictionary<ProductId, CatalogProduct>> GetAsync(Task<GetProductsResponse> answer, params ProductId[] ids)
    {
        _catalog.GetProductsAsync(Arg.Any<GetProductsRequest>(), deadline: Arg.Any<DateTime?>(), cancellationToken: Arg.Any<CancellationToken>())
            .ReturnsForAnyArgs(new AsyncUnaryCall<GetProductsResponse>(answer, Task.FromResult(new Metadata()), () => Status.DefaultSuccess, () => [], () => { }));
        _catalog.ClearReceivedCalls();
        return await new GrpcCatalogClient(_catalog, TimeProvider.System).GetProductsAsync(ids, TestContext.Current.CancellationToken);
    }
}
