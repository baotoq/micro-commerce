namespace MicroCommerce.E2ETests.Journeys;

/// <summary>The web app as an app on a phone (045).</summary>
[Trait("Journey", "Phone")]
public class PhoneTests(ShopFixture fixture) : BrowserTest(fixture)
{
    // 045 #2, FR-002, FR-003
    [Fact]
    public async Task Without_a_connection_the_shop_says_so_and_comes_back_by_itself()
    {
        await SignInAsync(Accounts.Buyer);
        await Page.EvaluateAsync("() => navigator.serviceWorker.ready.then(() => {})");
        await Page.GotoAsync("/cart");
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "Cart", Exact = true })).ToBeVisibleAsync();

        await Context.SetOfflineAsync(true);
        await Page.ReloadAsync();
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "The shop can't be reached" })).ToBeVisibleAsync();

        await Context.SetOfflineAsync(false);
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "Cart", Exact = true })).ToBeVisibleAsync();
        Page.Url.ShouldBe($"{Fixture.WebUrl}/cart");
    }

    // 045 FR-003
    [Fact]
    public async Task Nothing_that_the_shop_answered_stays_on_the_device()
    {
        await SignInAsync(Accounts.Buyer);
        await Page.EvaluateAsync("() => navigator.serviceWorker.ready.then(() => {})");
        await Page.GotoAsync("/cart");
        await Expect(Page.GetByRole(AriaRole.Heading, new() { Name = "Cart", Exact = true })).ToBeVisibleAsync();

        var kept = await Page.EvaluateAsync<string[]>(
            """
            async () => {
              const caches = await Promise.all((await window.caches.keys()).map((name) => window.caches.open(name)))
              const requests = await Promise.all(caches.map((cache) => cache.keys()))
              return requests.flat().map((request) => new URL(request.url).pathname)
            }
            """);
        kept.ShouldBe(["/offline.html"]);
    }

    // 045 #3, FR-004
    [Fact]
    public async Task On_a_phone_the_pages_are_tabs_at_the_bottom_of_the_screen()
    {
        await SignInAsync(Accounts.Buyer);
        await Page.SetViewportSizeAsync(390, 844);

        var tabs = Page.GetByRole(AriaRole.Navigation, new() { Name = "Main" });
        await tabs.GetByRole(AriaRole.Link, new() { Name = "Orders" }).ClickAsync();
        await Expect(tabs.GetByRole(AriaRole.Link, new() { Name = "Orders" })).ToHaveAttributeAsync("aria-current", "page");
        var box = (await tabs.BoundingBoxAsync())!;
        (box.Y + box.Height).ShouldBe(844, tolerance: 1);

        await tabs.GetByRole(AriaRole.Link, new() { Name = "Shop" }).ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Search)).ToBeVisibleAsync();
    }
}
