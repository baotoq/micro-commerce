using System.Diagnostics;

namespace MicroCommerce.FunctionalTests.Performance;

/// <summary>Its own app and database, so that the other tests don't slow it down.</summary>
public sealed class PerformanceApiFixture : ApiFixture;

/// <summary>
/// With 50 lines, 95% of Cart views answer in under 1 second. Explicit (opt-in): run with <c>--explicit only</c>.
/// </summary>
public class BuyingPerformanceTests(PerformanceApiFixture App) : TestBase<PerformanceApiFixture>
{
    private const int LineCount = 50;
    private const int BuyerCount = 20;

    [Fact(Explicit = true)]
    public async Task A_full_cart_is_shown_within_a_second()
    {
        var admin = App.NewAdmin();
        var productIds = new List<Guid>();
        for (var i = 0; i < LineCount; i++)
            productIds.Add((await admin.PublishedAsync(price: 10_000 + i, stock: 1_000)).Id);

        List<double> views = [];
        // One extra Buyer first, to warm up.
        for (var i = 0; i <= BuyerCount; i++)
        {
            var buyer = App.ClientFor(TestActor.Buyer());
            foreach (var id in productIds) await buyer.AddedToCartAsync(id);

            var stopwatch = Stopwatch.StartNew();
            (await buyer.CartAsync()).Lines.Count.ShouldBe(LineCount);
            if (i > 0) views.Add(stopwatch.Elapsed.TotalMilliseconds);
        }

        var p95 = views.Order().ElementAt((int)Math.Ceiling(views.Count * 0.95) - 1);
        Console.WriteLine($"p95 {p95:F0} ms per Cart view, over {BuyerCount} Buyers");
        p95.ShouldBeLessThan(1_000);
    }
}
