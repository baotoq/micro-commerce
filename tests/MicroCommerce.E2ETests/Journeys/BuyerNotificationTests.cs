using System.Text.RegularExpressions;
using static MicroCommerce.E2ETests.BuyingArrange;

namespace MicroCommerce.E2ETests.Journeys;

/// <summary>A Buyer is told what happened without reloading the page, and chooses the emails (019).</summary>
[Trait("Journey", "Buyer")]
public class BuyerNotificationTests(ShopFixture fixture) : BrowserTest(fixture)
{
    // US1 and SC-001
    [Fact]
    public async Task A_payment_in_one_tab_shows_up_in_the_bell_of_another()
    {
        var mug = await Fixture.PublishedProductAsync(TestRun.Unique("Announced mug"), Ct, 120_000, stock: 1);
        var buyer = await Accounts.CreateAsync("buyer", Ct);
        var order = await Fixture.PlaceOrderAsync(await Accounts.TokenAsync(buyer, Ct), mug, 1, Ct);
        await SignInAsync(buyer);
        await Expect(Page.GetByRole(AriaRole.Button, new() { Name = "Notifications", Exact = true })).ToBeVisibleAsync();

        var paying = await NewSignedInContextAsync(buyer);
        await paying.GotoAsync($"/orders/{order.Id}");
        await paying.GetByRole(AriaRole.Button, new() { Name = "Pay 150,000" }).ClickAsync();
        await paying.GetByRole(AriaRole.Button, new() { Name = "Approve" }).ClickAsync();
        await Expect(paying.GetByText("Your payment arrived on")).ToBeVisibleAsync();

        await Page.GetByRole(AriaRole.Button, new() { Name = "Notifications, 1 unread" }).ClickAsync();
        await Page.GetByRole(AriaRole.Menuitem, new() { Name = "Payment received" }).ClickAsync();
        await Expect(Page).ToHaveURLAsync(new Regex($"/orders/{order.Id}$", RegexOptions.None, TimeSpan.FromSeconds(1)));
        await Expect(Page.GetByRole(AriaRole.Button, new() { Name = "Notifications", Exact = true })).ToBeVisibleAsync();
    }

    // US3
    [Fact]
    public async Task A_buyer_turns_off_reminders_but_not_emails_about_money()
    {
        await SignInAsync(await Accounts.CreateAsync("buyer", Ct));
        await Page.GetByRole(AriaRole.Button, new() { Name = "Notifications", Exact = true }).ClickAsync();
        await Page.GetByRole(AriaRole.Menuitem, new() { Name = "See all and choose your emails" }).ClickAsync();
        await Expect(Page.GetByText("Nothing has happened yet. Payments")).ToBeVisibleAsync();
        var reminder = Page.GetByRole(AriaRole.Switch, new() { Name = "An Order is about to be cancelled" });
        await Expect(Page.GetByRole(AriaRole.Switch, new() { Name = "An Order is paid" })).ToBeDisabledAsync();

        await Page.RunAndWaitForResponseAsync(() => reminder.ClickAsync(), r => r.Request.Method == "PUT" && r.Ok);
        await Page.ReloadAsync();

        await Expect(reminder).Not.ToBeCheckedAsync();
    }
}
