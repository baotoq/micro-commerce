using System.Diagnostics;
using System.Net;

namespace MicroCommerce.FunctionalTests.Performance;

/// <summary>
/// With 50 lines from 20 Merchants, 95% of Cart views answer in under 1 second (006 SC-002) and 95% of
/// placements in under 3 seconds (008 SC-002). Explicit (opt-in): run with <c>--explicit only</c>.
/// </summary>
public class BuyingPerformanceTests(PerformanceApiFixture App) : TestBase<PerformanceApiFixture>
{
    private const int LineCount = 50;
    private const int MerchantCount = 20;
    private const int BuyerCount = 20;

    [Fact(Explicit = true)]
    public async Task A_full_cart_is_shown_within_a_second_and_placed_within_three()
    {
        var merchants = new List<HttpClient>();
        for (var i = 0; i < MerchantCount; i++) merchants.Add((await App.NewMerchantAsync()).Client);
        var variantIds = new List<Guid>();
        for (var i = 0; i < LineCount; i++)
            variantIds.Add((await merchants[i % MerchantCount].PublishedAsync(price: 10_000 + i, stock: 1_000)).Variants[0].Id);

        List<double> views = [], placements = [];
        // One extra Buyer first, to warm up.
        for (var i = 0; i <= BuyerCount; i++)
        {
            var buyer = App.ClientFor(TestActor.Buyer());
            foreach (var id in variantIds) await buyer.AddedToCartAsync(id);

            var stopwatch = Stopwatch.StartNew();
            var cart = await buyer.CartAsync();
            var view = stopwatch.Elapsed.TotalMilliseconds;
            cart.Lines.Count.ShouldBe(LineCount);

            stopwatch.Restart();
            (await buyer.PlaceAsync(cart.Total)).StatusCode.ShouldBe(HttpStatusCode.Created);
            if (i == 0) continue;
            views.Add(view);
            placements.Add(stopwatch.Elapsed.TotalMilliseconds);
        }

        Console.WriteLine($"SC-002: p95 {P95(views):F0} ms per Cart view and {P95(placements):F0} ms per placement, over {BuyerCount} Buyers");
        P95(views).ShouldBeLessThan(1_000);
        P95(placements).ShouldBeLessThan(3_000);
    }

    private static double P95(List<double> timings) => timings.Order().ElementAt((int)Math.Ceiling(timings.Count * 0.95) - 1);
}
