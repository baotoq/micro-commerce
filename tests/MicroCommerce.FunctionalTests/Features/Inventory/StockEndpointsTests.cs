using System.Net;
using System.Net.Http.Json;

namespace MicroCommerce.FunctionalTests.Features.Inventory;

/// <summary>What Buyers and Admins see of the stock, and how an Admin sets it (041).</summary>
public class StockEndpointsTests(ApiFixture app) : TestBase<ApiFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Anyone_reads_the_availability_of_several_products_at_once()
    {
        var admin = app.NewAdmin();
        var (mug, bowl, uncounted) = (await admin.PublishedAsync(stock: 5), await admin.PublishedAsync(stock: 1), Guid.NewGuid());
        var buyer = app.ClientFor(TestActor.Buyer());
        await buyer.AddedToCartAsync(bowl.Id);
        await buyer.PlacedAsync();

        // The same Product twice is no reason to fail.
        var found = await app.Client.GetFromJsonAsync<List<AvailabilityDto>>(
            $"/api/availability?productIds={mug.Id}&productIds={bowl.Id}&productIds={uncounted}&productIds={mug.Id}", Ct);

        found!.ShouldBe([new AvailabilityDto(mug.Id, 5), new AvailabilityDto(bowl.Id, 0), new AvailabilityDto(uncounted, 0)], ignoreOrder: true);
    }

    [Fact]
    public async Task An_admin_counts_a_product_for_the_first_time_and_then_again()
    {
        var admin = app.NewAdmin();
        var id = Guid.NewGuid();
        (await admin.StockAsync(id)).ShouldBe(new StockDto(id, 0, 0, 0));

        var first = await SavedAsync(await admin.SetStockAsync(id, 7, version: 0));
        var second = await SavedAsync(await admin.SetStockAsync(id, 3, first.Version));

        first.Stock.ShouldBe(7);
        second.Stock.ShouldBe(3);
        second.Version.ShouldBeGreaterThan(first.Version);
        (await admin.StockAsync(id)).ShouldBe(second);
    }

    [Fact]
    public async Task A_change_from_an_old_version_is_refused()
    {
        var admin = app.NewAdmin();
        var product = await admin.PublishedAsync(stock: 5);
        await SavedAsync(await admin.SetStockAsync(product.Id, 6, product.StockVersion));

        foreach (var version in new[] { 0, product.StockVersion })
        {
            var response = await admin.SetStockAsync(product.Id, 9, version);
            response.StatusCode.ShouldBe(HttpStatusCode.Conflict);
            (await response.ProblemAsync()).Type.ShouldBe("stock-version-conflict");
        }

        (await admin.StockAsync(product.Id)).Stock.ShouldBe(6);
    }

    [Fact]
    public async Task Of_many_first_counts_at_once_one_is_kept()
    {
        var admin = app.NewAdmin();
        var id = Guid.NewGuid();

        var responses = await Task.WhenAll(Enumerable.Range(1, 8).Select(stock => admin.SetStockAsync(id, stock, version: 0)));

        var saved = responses.Single(r => r.StatusCode == HttpStatusCode.OK);
        responses.Except([saved]).ShouldAllBe(r => r.StatusCode == HttpStatusCode.Conflict);
        (await admin.StockAsync(id)).ShouldBe(await SavedAsync(saved));
    }

    [Fact]
    public async Task What_is_missing_or_wrong_is_named()
    {
        var admin = app.NewAdmin();

        var response = await admin.PutAsJsonAsync($"/api/admin/stock/{Guid.NewGuid()}", new { stock = -1 }, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await response.ProblemAsync()).Errors!.Keys.ShouldBe(["stock", "version"], ignoreOrder: true);
        var tooMany = string.Join('&', Enumerable.Range(0, 101).Select(_ => $"productIds={Guid.NewGuid()}"));
        (await app.Client.GetAsync("/api/availability", Ct)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await app.Client.GetAsync($"/api/availability?{tooMany}", Ct)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Only_an_admin_sees_and_sets_the_stock()
    {
        var id = Guid.NewGuid();
        var buyer = app.ClientFor(TestActor.Buyer());

        (await app.Client.GetAsync($"/api/admin/stock?productIds={id}", Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await app.Client.SetStockAsync(id, 1, 0)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        (await buyer.GetAsync($"/api/admin/stock?productIds={id}", Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await buyer.SetStockAsync(id, 1, 0)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    private static async Task<StockDto> SavedAsync(HttpResponseMessage response)
    {
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<StockDto>(Ct))!;
    }
}
