namespace MicroCommerce.E2ETests.Journeys;

/// <summary>
/// Passkeys through Keycloak's real pages (feature 029). Playwright's virtual authenticator stands in
/// for the device's fingerprint reader or face scanner and approves every request.
/// </summary>
[Trait("Journey", "SignIn")]
public class PasskeyTests(MarketplaceFixture fixture) : BrowserTest(fixture)
{
    // US1 #1, US2 #1
    [Fact]
    public async Task An_account_adds_a_passkey_and_signs_in_with_it_instead_of_a_password()
    {
        var account = await Accounts.CreateAsync("passkey", Ct);
        await Context.Credentials.InstallAsync();
        await SignInAsync(account);

        await Page.GetByRole(AriaRole.Button, new() { Name = "Add a passkey" }).ClickAsync();
        await Page.GetByRole(AriaRole.Button, new() { Name = "Register" }).ClickAsync();
        await Expect(Page.GetByRole(AriaRole.Status)).ToContainTextAsync("Passkey added");

        var added = (await Context.Credentials.GetAsync()).ShouldHaveSingleItem();

        await Page.GetByRole(AriaRole.Button, new() { Name = "Sign out" }).ClickAsync();
        await Page.GetByRole(AriaRole.Button, new() { Name = "Sign in" }).ClickAsync();

        // Keycloak's sign-in page asks for a passkey as soon as it opens, and the virtual authenticator answers
        // at once, so there is nothing to type or click. A person picks the passkey from the browser's prompt.
        await Expect(Page.GetByText(account.DisplayName, new() { Exact = true })).ToBeVisibleAsync();
        var used = (await Context.Credentials.GetAsync()).ShouldHaveSingleItem();
        used.SignCount.ShouldBeGreaterThan(added.SignCount, "The passkey itself must have signed the Account in.");
    }

    // US1 #2
    [Fact]
    public async Task An_account_that_cancels_adding_a_passkey_stays_signed_in_without_one()
    {
        var account = await Accounts.CreateAsync("passkey", Ct);
        await SignInAsync(account);

        await Page.GetByRole(AriaRole.Button, new() { Name = "Add a passkey" }).ClickAsync();
        await Page.GetByRole(AriaRole.Button, new() { Name = "Cancel" }).ClickAsync();

        await Expect(Page.GetByText(account.DisplayName, new() { Exact = true })).ToBeVisibleAsync();
        await Expect(Page.GetByRole(AriaRole.Status)).ToHaveCountAsync(0);
    }
}
