using System.Net;
using System.Net.Http.Json;
using ClickHouse.Driver;
using MicroCommerce.ApiService.Features.Traffic;
using MicroCommerce.ApiService.Features.Traffic.Data;
using MicroCommerce.Domain.Catalog;
using MicroCommerce.Domain.SharedKernel;
using MicroCommerce.Domain.Traffic;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MicroCommerce.FunctionalTests.Features.Traffic;

public sealed record DayViewsDto(DateOnly Date, long Views);

public sealed record ProductTrafficDto(Guid ProductId, string Name, long Views);

public sealed record KeywordPopularityDto(string Keyword, long Searches, long ViewsOfYourProducts);

public sealed record TrafficDto(
    DateOnly From, DateOnly To, long TotalViews, long PreviousTotalViews,
    List<DayViewsDto> ViewsByDay, List<ProductTrafficDto> TopProducts, List<KeywordPopularityDto> TopKeywords);

/// <summary>
/// Views and searches go through the public operations into PostgreSQL, ClickHouse replicates them for
/// real, and the Merchant reads its figures from there (030, User Stories 1 to 3).
/// </summary>
public class TrafficEndpointsTests(ApiFixture App) : TestBase<ApiFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Word() => $"kw{Guid.NewGuid():N}"[..16];

    [Fact]
    public async Task Views_reach_only_the_products_own_merchant_most_viewed_first()
    {
        var (merchant, _, _) = await App.NewMerchantAsync();
        var (other, _, _) = await App.NewMerchantAsync();
        var mug = await merchant.PublishAsync(await merchant.CreateSimpleProductAsync());
        var bowl = await merchant.PublishAsync(await merchant.CreateSimpleProductAsync());
        var others = await other.PublishAsync(await other.CreateSimpleProductAsync());

        await ViewAsync(App.Client, mug.Id);
        await ViewAsync(App.Client, bowl.Id);
        await ViewAsync(App.ClientFor(TestActor.Buyer()), bowl.Id);
        await ViewAsync(App.Client, others.Id);

        var traffic = await TrafficOnceAsync(merchant, t => t.TotalViews >= 3);

        traffic.TotalViews.ShouldBe(3);
        traffic.PreviousTotalViews.ShouldBe(0);
        traffic.TopProducts.ShouldBe([new(bowl.Id, bowl.Name, 2), new(mug.Id, mug.Name, 1)]);
        traffic.ViewsByDay.Count.ShouldBe(30);
        traffic.ViewsByDay[0].Date.ShouldBe(traffic.From);
        traffic.ViewsByDay[^1].ShouldBe(new(traffic.To, 3));
        (await TrafficOnceAsync(other, t => t.TotalViews >= 1)).TopProducts.ShouldHaveSingleItem().ProductId.ShouldBe(others.Id);
    }

    [Fact]
    public async Task A_merchant_viewing_its_own_product_is_not_counted()
    {
        var (merchant, _, _) = await App.NewMerchantAsync();
        var mug = await merchant.PublishAsync(await merchant.CreateSimpleProductAsync());

        await ViewAsync(merchant, mug.Id);
        await ViewAsync(App.Client, mug.Id); // arrives after the uncounted one, so waiting for it is enough

        (await TrafficOnceAsync(merchant, t => t.TotalViews >= 1)).TotalViews.ShouldBe(1);
    }

    [Fact]
    public async Task Keywords_count_searches_marketplace_wide_and_views_per_merchant()
    {
        var word = Word();
        var rare = Word();
        var (merchant, _, _) = await App.NewMerchantAsync();
        var (other, _, _) = await App.NewMerchantAsync();
        var mug = await merchant.PublishAsync(await merchant.CreateSimpleProductAsync());

        await SearchAsync(rare);
        await SearchAsync(rare);
        await SearchAsync($"{word} mug");
        await SearchAsync($"  {word.ToUpperInvariant()}   MUG ");
        await SearchAsync($"{word} mug");
        await ViewAsync(App.Client, mug.Id, $"{word} Mug");

        bool Arrived(TrafficDto t) => t.TopKeywords.Any(k => k.Keyword == $"{word} mug");
        var own = await TrafficOnceAsync(merchant, t => Arrived(t) && t.TotalViews == 1);
        own.TopKeywords.Single(k => k.Keyword == $"{word} mug").ShouldBe(new($"{word} mug", 3, 1));
        own.TopKeywords.ShouldNotContain(k => k.Keyword == rare);
        var others = await TrafficOnceAsync(other, Arrived);
        others.TopKeywords.Single(k => k.Keyword == $"{word} mug").ShouldBe(new($"{word} mug", 3, 0));
    }

    [Fact]
    public async Task Views_fall_on_their_day_in_vietnam_and_in_the_right_period()
    {
        var (merchant, shop, _) = await App.NewMerchantAsync();
        var mug = await merchant.PublishAsync(await merchant.CreateSimpleProductAsync());
        var period = TrafficPeriod.LastDays(7, DateTimeOffset.UtcNow);
        await using (var scope = App.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TrafficDbContext>();
            foreach (var at in new[]
            {
                period.Start, // midnight in Vietnam, 17:00 the day before in UTC
                period.Start.AddMilliseconds(-1),
                period.Previous.Start,
                period.Previous.Start.AddMilliseconds(-1), // before both periods
            })
            {
                db.ProductViews.Add(ProductView.Record(ProductId.From(mug.Id), MerchantId.From(shop.MerchantId), null, null, at.ToUniversalTime())!);
            }

            await db.SaveChangesAsync(Ct);
        }

        var week = await TrafficOnceAsync(merchant, t => t.TotalViews >= 1, days: 7);

        week.TotalViews.ShouldBe(1);
        week.ViewsByDay[0].ShouldBe(new(period.From, 1));
        week.PreviousTotalViews.ShouldBe(2);
        (await TrafficOnceAsync(merchant, _ => true, days: 30)).TotalViews.ShouldBe(4);
    }

    [Fact]
    public async Task Viewed_products_stay_listed_after_they_are_unpublished()
    {
        var (merchant, _, _) = await App.NewMerchantAsync();
        var mug = await merchant.PublishAsync(await merchant.CreateSimpleProductAsync());
        await ViewAsync(App.Client, mug.Id);
        (await merchant.PostAsJsonAsync($"/api/merchant/products/{mug.Id}/unpublish", new { version = mug.Version }, Ct)).EnsureSuccessStatusCode();

        (await TrafficOnceAsync(merchant, t => t.TotalViews >= 1)).TopProducts.ShouldHaveSingleItem().Name.ShouldBe(mug.Name);
    }

    [Fact]
    public async Task Only_published_products_can_be_viewed()
    {
        var (merchant, shop, _) = await App.NewMerchantAsync();
        var draft = await merchant.CreateSimpleProductAsync();

        (await PostViewAsync(App.Client, draft.Id, null)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await PostViewAsync(App.Client, Guid.NewGuid(), null)).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        await using var scope = App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TrafficDbContext>();
        (await db.ProductViews.AnyAsync(v => v.MerchantId == MerchantId.From(shop.MerchantId), Ct)).ShouldBeFalse();
    }

    [Fact]
    public async Task Blank_or_long_searches_are_refused()
    {
        foreach (var query in new[] { "", "   ", new string('a', 201), null })
        {
            var response = await App.Client.PostAsJsonAsync("/api/marketplace/searches", new { query }, Ct);
            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            (await response.ProblemAsync()).Errors!.ShouldContainKey("query");
        }

        var view = await PostViewAsync(App.Client, Guid.NewGuid(), new string('a', 201));
        view.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await view.ProblemAsync()).Errors!.ShouldContainKey("searchQuery");
    }

    [Fact]
    public async Task The_overview_needs_a_merchant_and_a_known_period()
    {
        (await App.Client.GetAsync("/api/merchant/traffic", Ct)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        var buyer = await App.ClientFor(TestActor.Buyer()).GetAsync("/api/merchant/traffic", Ct);
        buyer.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await buyer.ProblemAsync()).Type.ShouldBe("merchant-required");

        var (merchant, _, _) = await App.NewMerchantAsync();
        (await merchant.GetAsync("/api/merchant/traffic?days=31", Ct)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task An_unreachable_clickhouse_is_reported_as_unavailable()
    {
        // Nothing listens on port 1. The endpoint turns this exception into 503 traffic-unavailable.
        using var clickHouse = new ClickHouseClient("Host=127.0.0.1;Port=1;Username=traffic;Timeout=2");
        var report = new TrafficReport(clickHouse);

        await Should.ThrowAsync<TrafficUnavailableException>(
            () => report.ReadAsync(MerchantId.New(), TrafficPeriod.LastDays(7, DateTimeOffset.UtcNow), Ct));
    }

    [Fact]
    public async Task An_environment_without_clickhouse_reports_the_figures_as_unavailable() =>
        await Should.ThrowAsync<TrafficUnavailableException>(
            () => new TrafficReport().ReadAsync(MerchantId.New(), TrafficPeriod.LastDays(7, DateTimeOffset.UtcNow), Ct));

    private static Task<HttpResponseMessage> PostViewAsync(HttpClient client, Guid productId, string? searchQuery) =>
        client.PostAsJsonAsync($"/api/marketplace/products/{productId}/views", new { searchQuery }, Ct);

    private static async Task ViewAsync(HttpClient client, Guid productId, string? searchQuery = null) =>
        (await PostViewAsync(client, productId, searchQuery)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

    private async Task SearchAsync(string query) =>
        (await App.Client.PostAsJsonAsync("/api/marketplace/searches", new { query }, Ct)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

    /// <summary>The overview once replication has delivered what the test waits for, within SC-001's 10 seconds.</summary>
    private static async Task<TrafficDto> TrafficOnceAsync(HttpClient merchant, Func<TrafficDto, bool> arrived, int days = 30)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (true)
        {
            var traffic = (await merchant.GetFromJsonAsync<TrafficDto>($"/api/merchant/traffic?days={days}", Ct))!;
            if (arrived(traffic)) return traffic;
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"Views or searches didn't reach ClickHouse in 10 s. Last seen: {traffic}");
            await Task.Delay(200, Ct);
        }
    }
}
