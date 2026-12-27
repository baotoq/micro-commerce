namespace MicroCommerce.E2ETests.Journeys;

/// <summary>
/// Browser sign-in through Keycloak's real page (User Story 1). Replaces the manual check in
/// 001's quickstart, Scenario 2 (SC-007).
/// </summary>
[Trait("Journey", "SignIn")]
public class SignInTests(MarketplaceFixture fixture) : BrowserTest(fixture)
{
    // US1 #2
    [Fact]
    public async Task An_account_signs_in_through_the_identity_provider_and_sees_itself()
    {
        await SignInAsync(Accounts.Buyer);

        await Expect(Page.GetByText("Bea Buyer", new() { Exact = true })).ToBeVisibleAsync();
        await Expect(Page.GetByRole(AriaRole.Link, new() { Name = "Open your Shop" })).ToBeVisibleAsync();
        await Expect(Page.GetByRole(AriaRole.Link, new() { Name = "Platform operations" })).ToHaveCountAsync(0);
    }

    // US1 #2
    [Fact]
    public async Task A_platform_operator_signs_in_and_sees_the_platform_operator_role()
    {
        await SignInAsync(Accounts.Operator);

        await Expect(Page.GetByText("Olive Operator", new() { Exact = true })).ToBeVisibleAsync();
        await Expect(Page.GetByRole(AriaRole.Link, new() { Name = "Platform operations" })).ToBeVisibleAsync();
        await Page.GetByRole(AriaRole.Button, new() { Name = "Olive Operator" }).ClickAsync();
        await Expect(Page.GetByText("Platform Operator", new() { Exact = true })).ToBeVisibleAsync();
    }

    [Fact]
    public async Task An_account_signs_out_and_its_pages_are_closed_to_the_next_person()
    {
        await SignInAsync(Accounts.Buyer);

        await ChooseFromAccountMenuAsync(Accounts.Buyer, "Sign out");

        await Expect(Page.GetByRole(AriaRole.Button, new() { Name = "Sign in" })).ToBeVisibleAsync();
        await Page.GotoAsync("/checkouts");
        await Expect(Page.GetByText("Sign in to see your Checkouts.")).ToBeVisibleAsync();
        await Page.GotoAsync("/merchant");
        await Expect(Page.GetByText("Sign in to use the Merchant Centre.")).ToBeVisibleAsync();
        await Page.GotoAsync("/ops");
        await Expect(Page.GetByText("Sign in as a Platform Operator.")).ToBeVisibleAsync();
    }
}
