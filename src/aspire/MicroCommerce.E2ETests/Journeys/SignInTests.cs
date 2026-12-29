namespace MicroCommerce.E2ETests.Journeys;

/// <summary>
/// Browser sign-in through Keycloak's real page (User Story 1). Replaces the manual check in
/// 001's quickstart, Scenario 2 (SC-007).
/// </summary>
[Trait("Journey", "SignIn")]
public class SignInTests(ShopFixture fixture) : BrowserTest(fixture)
{
    // US1 #2
    [Fact]
    public async Task An_account_signs_in_through_the_identity_provider_and_sees_itself()
    {
        await SignInAsync(Accounts.Buyer);

        await Expect(Page.GetByText("Bea Buyer", new() { Exact = true })).ToBeVisibleAsync();
        await Expect(Page.GetByRole(AriaRole.Link, new() { Name = "Orders" })).ToBeVisibleAsync();
        await Expect(Page.GetByRole(AriaRole.Link, new() { Name = "Admin", Exact = true })).ToHaveCountAsync(0);
    }

    // US1 #2
    [Fact]
    public async Task An_admin_signs_in_and_sees_the_admin_role()
    {
        await SignInAsync(Accounts.Admin);

        await Expect(Page.GetByText("Ada Admin", new() { Exact = true })).ToBeVisibleAsync();
        await Expect(Page.GetByRole(AriaRole.Link, new() { Name = "Admin", Exact = true })).ToBeVisibleAsync();
        await Page.GetByRole(AriaRole.Button, new() { Name = "Ada Admin" }).ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Menu).GetByText("Admin", new() { Exact = true })).ToBeVisibleAsync();
    }

    [Fact]
    public async Task An_account_signs_out_and_its_pages_are_closed_to_the_next_person()
    {
        await SignInAsync(Accounts.Buyer);

        await ChooseFromAccountMenuAsync(Accounts.Buyer, "Sign out");

        await Expect(Page.GetByRole(AriaRole.Button, new() { Name = "Sign in" })).ToBeVisibleAsync();
        await Page.GotoAsync("/orders");
        await Expect(Page.GetByText("Sign in to see your Orders.")).ToBeVisibleAsync();
        await Page.GotoAsync("/admin");
        await Expect(Page.GetByText("Sign in as an Admin.")).ToBeVisibleAsync();
    }

    [Fact]
    public async Task An_account_whose_session_has_ended_is_asked_to_sign_in_again()
    {
        await Page.Clock.InstallAsync();
        await SignInAsync(Accounts.Buyer);
        await Page.GetByRole(AriaRole.Link, new() { Name = "Orders" }).ClickAsync();

        // Signing out in another tab ends the session at the identity provider, as staying away for too long does.
        var otherTab = await Context.NewPageAsync();
        await otherTab.GotoAsync("/");
        await otherTab.GetByRole(AriaRole.Button, new() { Name = "Sign in" }).ClickAsync();
        await otherTab.GetByRole(AriaRole.Button, new() { Name = Accounts.Buyer.DisplayName }).ClickAsync();
        await otherTab.GetByRole(AriaRole.Menuitem, new() { Name = "Sign out" }).ClickAsync();
        await Expect(otherTab.GetByRole(AriaRole.Button, new() { Name = "Sign in" })).ToBeVisibleAsync();

        // Past the five minutes that a token lasts, so this tab asks for a new one.
        await Page.Clock.FastForwardAsync("10:00");

        await Expect(Page.GetByRole(AriaRole.Alert)).ToHaveTextAsync("Your session has ended. Sign in again to continue.");
        await Expect(Page.GetByText("Sign in to see your Orders.")).ToBeVisibleAsync();
        await Expect(Page.GetByRole(AriaRole.Button, new() { Name = "Sign in" })).ToBeVisibleAsync();
    }
}
