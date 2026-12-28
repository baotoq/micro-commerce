using static MicroCommerce.E2ETests.BuyingArrange;

namespace MicroCommerce.E2ETests.Journeys;

/// <summary>An Admin sends out what Buyers paid for, and the Buyer learns of it (042).</summary>
[Trait("Journey", "Admin")]
public class AdminOrdersTests(ShopFixture fixture) : BrowserTest(fixture)
{
    [Fact]
    public async Task An_admin_marks_a_paid_order_as_delivered_and_the_buyer_is_told()
    {
        var buyer = await Accounts.CreateAsync("buyer", Ct);
        var order = await PlacedAsync(buyer);
        await SignInAsync(Accounts.Admin);
        await Page.GotoAsync("/admin/orders");
        await Expect(CardOf(order)).ToContainTextAsync("Awaiting Payment");
        await Expect(DeliverButton(order)).ToHaveCountAsync(0);

        var shopping = await NewSignedInContextAsync(buyer);
        await shopping.GotoAsync($"/orders/{order.Id}");
        await shopping.GetByRole(AriaRole.Button, new() { Name = "Pay 150,000" }).ClickAsync();
        await shopping.GetByRole(AriaRole.Button, new() { Name = "Approve" }).ClickAsync();
        await Expect(shopping.GetByText("Your payment arrived on")).ToBeVisibleAsync();
        await Expect(shopping.GetByRole(AriaRole.Button, new() { Name = "Notifications, 1 unread" })).ToBeVisibleAsync();

        await Page.ReloadAsync();
        await Page.GetByLabel("Status").SelectOptionAsync("Paid");
        await DeliverButton(order).ClickAsync();
        await Page.GetByRole(AriaRole.Alertdialog).GetByRole(AriaRole.Button, new() { Name = "Mark as delivered" }).ClickAsync();

        // It leaves the list of Paid Orders and joins the Delivered ones.
        await Expect(CardOf(order)).ToHaveCountAsync(0);
        await Page.GetByLabel("Status").SelectOptionAsync("Delivered");
        await Expect(CardOf(order)).ToContainTextAsync("Delivered on");
        await Expect(DeliverButton(order)).ToHaveCountAsync(0);

        await shopping.GetByRole(AriaRole.Button, new() { Name = "Notifications, 2 unread" }).ClickAsync();
        await shopping.GetByRole(AriaRole.Menuitem, new() { Name = "Your Order was delivered" }).ClickAsync();
        await shopping.ReloadAsync();
        await Expect(shopping.GetByText("Delivered", new() { Exact = true })).ToBeVisibleAsync();
    }

    private async Task<PlacedOrder> PlacedAsync(TestAccount buyer)
    {
        var mug = await Fixture.PublishedProductAsync(TestRun.Unique("Delivered mug"), Ct, 120_000, stock: 1);
        return await Fixture.PlaceOrderAsync(await Accounts.TokenAsync(buyer, Ct), mug, 1, Ct);
    }

    private ILocator CardOf(PlacedOrder order) =>
        Page.GetByRole(AriaRole.Listitem).Filter(new() { HasText = order.Id.ToString() });

    private ILocator DeliverButton(PlacedOrder order) =>
        CardOf(order).GetByRole(AriaRole.Button, new() { Name = "Mark as delivered" });
}
