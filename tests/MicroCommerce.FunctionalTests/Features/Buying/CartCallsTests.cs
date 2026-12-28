using Grpc.Core;
using MicroCommerce.Contracts.Cart.V1;

namespace MicroCommerce.FunctionalTests.Features.Buying;

/// <summary>What Checkout asks of a Cart with gRPC (040 FR-004, FR-005).</summary>
public class CartCallsTests(ApiFixture app) : TestBase<ApiFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private CartService.CartServiceClient Carts => new(app.CallsFromService());

    [Fact]
    public async Task It_reads_the_cart_in_the_order_the_products_were_added()
    {
        var (actor, mug, bowl) = await BuyerWithTwoProductsAsync();

        (await LinesAsync(actor)).ShouldBe([Line(mug, 2), Line(bowl, 1)]);
        (await LinesAsync(TestActor.Buyer())).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_purchase_leaves_the_cart_once_and_what_was_added_since_stays()
    {
        var (actor, mug, bowl) = await BuyerWithTwoProductsAsync();
        var request = Purchase(actor, Line(mug, 2), Line(bowl, 1));
        await app.ClientFor(actor).AddedToCartAsync(mug, 3);

        // Checkout asks again when it doesn't know whether the first time worked, also at the same time.
        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Carts.RemovePurchaseAsync(request, cancellationToken: Ct).ResponseAsync));
        await Carts.RemovePurchaseAsync(request, cancellationToken: Ct);

        (await LinesAsync(actor)).ShouldBe([Line(mug, 3)]);
    }

    [Fact]
    public async Task Buying_what_the_cart_no_longer_has_changes_nothing()
    {
        var (actor, mug, bowl) = await BuyerWithTwoProductsAsync();

        await Carts.RemovePurchaseAsync(Purchase(actor, Line(mug, 5), Line(Guid.NewGuid(), 1)), cancellationToken: Ct);
        await Carts.RemovePurchaseAsync(Purchase(TestActor.Buyer(), Line(mug, 1)), cancellationToken: Ct);

        (await LinesAsync(actor)).ShouldBe([Line(bowl, 1)]);
    }

    [Fact]
    public async Task A_purchase_and_the_buyers_own_changes_at_the_same_time_are_both_kept()
    {
        var (actor, mug, bowl) = await BuyerWithTwoProductsAsync();
        var buyer = app.ClientFor(actor);

        var removal = Carts.RemovePurchaseAsync(Purchase(actor, Line(mug, 2)), cancellationToken: Ct).ResponseAsync;
        var added = 0;
        // The Buyer is told when they lose, so only what was accepted counts.
        for (var i = 0; i < 10; i++) added += (await buyer.AddToCartAsync(bowl)).IsSuccessStatusCode ? 1 : 0;
        await removal;

        (await LinesAsync(actor)).ShouldBe([Line(bowl, 1 + added)]);
    }

    [Fact]
    public async Task A_call_without_the_right_token_or_with_a_wrong_id_is_refused()
    {
        var stranger = new CartService.CartServiceClient(app.CallsFromService("guess"));

        (await Should.ThrowAsync<RpcException>(stranger.GetCartAsync(new GetCartRequest { AccountId = Guid.NewGuid().ToString() }, cancellationToken: Ct).ResponseAsync))
            .StatusCode.ShouldBe(StatusCode.Unauthenticated);
        (await Should.ThrowAsync<RpcException>(Carts.GetCartAsync(new GetCartRequest { AccountId = "nonsense" }, cancellationToken: Ct).ResponseAsync))
            .StatusCode.ShouldBe(StatusCode.InvalidArgument);
    }

    private async Task<(TestActor Actor, Guid Mug, Guid Bowl)> BuyerWithTwoProductsAsync()
    {
        var admin = app.NewAdmin();
        var (mug, bowl) = ((await admin.PublishedAsync()).Id, (await admin.PublishedAsync()).Id);
        var actor = TestActor.Buyer();
        var buyer = app.ClientFor(actor);
        await buyer.AddedToCartAsync(mug, 2);
        await buyer.AddedToCartAsync(bowl);
        return (actor, mug, bowl);
    }

    private async Task<IReadOnlyList<CartLine>> LinesAsync(TestActor actor) =>
        (await Carts.GetCartAsync(new GetCartRequest { AccountId = actor.Subject }, cancellationToken: Ct)).Lines;

    private static CartLine Line(Guid product, int quantity) => new() { ProductId = product.ToString(), Quantity = quantity };

    private static RemovePurchaseRequest Purchase(TestActor actor, params CartLine[] lines)
    {
        var request = new RemovePurchaseRequest { OrderId = Guid.NewGuid().ToString(), AccountId = actor.Subject };
        request.Lines.AddRange(lines);
        return request;
    }
}
