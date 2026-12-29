namespace MicroCommerce.E2ETests;

/// <summary>
/// Base class for every browser test: each test gets its own browser context and page, so tests
/// never share cookies or storage (FR-014). Tracing starts only after sign-in, never while the
/// Keycloak password is typed, because a trace records every <c>fill</c> value (research R6).
/// </summary>
public abstract class BrowserTest(ShopFixture fixture) : IAsyncLifetime
{
    private const float DefaultTimeout = 10_000;

    private readonly List<TracedPage> _pages = [];

    protected ShopFixture Fixture { get; } = fixture;

    protected TestAccounts Accounts => Fixture.Accounts;

    /// <summary>The test's main page.</summary>
    protected IPage Page => Main.Page;

    protected IBrowserContext Context => Main.Context;

    private TracedPage Main => _pages[0];

    protected static CancellationToken Ct => TestContext.Current.CancellationToken;

    public virtual async ValueTask InitializeAsync()
    {
        SetDefaultExpectTimeout(DefaultTimeout);
        _pages.Add(await NewPageAsync("main"));
    }

    public virtual async ValueTask DisposeAsync()
    {
        var failed = TestContext.Current.TestState?.Result == TestResult.Failed;
        foreach (var page in _pages)
        {
            if (failed) await KeepEvidenceAsync(page);
            await page.Context.DisposeAsync();
        }
    }

    /// <summary>Opens <paramref name="path"/> signed out, tracing from the start.</summary>
    protected async Task<IPage> VisitAsync(string path)
    {
        await StartTracingAsync(Main);
        await Page.GotoAsync(path);
        return Page;
    }

    /// <summary>Signs the main page in through the identity provider's real sign-in page (FR-007).</summary>
    protected Task SignInAsync(TestAccount account) => SignInAsync(Main, account);

    /// <summary>Signs in through a page's own sign-in button instead of the header's.</summary>
    protected Task SignInFromAsync(string path, string buttonName, TestAccount account) => SignInAsync(Main, account, path, buttonName);

    /// <summary>Another signed-out context, for "a visitor now sees…" steps. Traced from the start.</summary>
    protected async Task<IPage> NewVisitorContextAsync()
    {
        var page = await NewPageAsync($"visitor-{_pages.Count}");
        _pages.Add(page);
        await StartTracingAsync(page);
        return page.Page;
    }

    /// <summary>Another context, signed in as <paramref name="account"/>. Traced from after sign-in.</summary>
    protected async Task<IPage> NewSignedInContextAsync(TestAccount account)
    {
        var page = await NewPageAsync($"signed-in-{_pages.Count}");
        _pages.Add(page);
        await SignInAsync(page, account);
        return page.Page;
    }

    private async Task SignInAsync(TracedPage traced, TestAccount account, string path = "/", string buttonName = "Sign in")
    {
        // A trace started before this point would capture the password typed below.
        traced.Tracing.ShouldBeFalse("Tracing must start only after the Keycloak password is submitted (research R6).");

        var page = traced.Page;
        await page.GotoAsync(path);
        await page.GetByRole(AriaRole.Button, new() { Name = buttonName, Exact = true }).ClickAsync();

        // The real Keycloak page, not a bypass (FR-007).
        await Expect(page).ToHaveURLAsync(new System.Text.RegularExpressions.Regex("^" + System.Text.RegularExpressions.Regex.Escape(Fixture.KeycloakUrl)));
        await page.GetByLabel("Username or email").FillAsync(account.Username);
        await page.GetByLabel("Password", new() { Exact = true }).FillAsync(account.Password);
        await page.GetByRole(AriaRole.Button, new() { Name = "Sign In" }).ClickAsync();

        await Expect(page.GetByRole(AriaRole.Button, new() { Name = account.DisplayName, Exact = true })).ToBeVisibleAsync();

        await StartTracingAsync(traced);
    }

    /// <summary>Opens the signed-in Account's menu in the header and chooses an item.</summary>
    protected async Task ChooseFromAccountMenuAsync(TestAccount account, string item)
    {
        await Page.GetByRole(AriaRole.Button, new() { Name = account.DisplayName, Exact = true }).ClickAsync();
        await Page.GetByRole(AriaRole.Menuitem, new() { Name = item }).ClickAsync();
    }

    /// <summary>Waits until the image has its file. Fails when that is missing or broken.</summary>
    protected static Task ExpectLoadedAsync(ILocator image) => image.EvaluateAsync("img => img.decode()");

    /// <summary>
    /// Repeats <paramref name="refresh"/> until <paramref name="assertion"/> holds, for a page that only shows a
    /// change when it is read again. Give the assertion a short timeout: that is the pause between two reads.
    /// </summary>
    protected static async Task EventuallyAsync(Func<Task> refresh, Func<Task> assertion, TimeSpan? within = null)
    {
        var deadline = DateTimeOffset.UtcNow + (within ?? TimeSpan.FromSeconds(30));
        while (true)
        {
            await refresh();
            try
            {
                await assertion();
                return;
            }
            catch (PlaywrightException) when (DateTimeOffset.UtcNow < deadline)
            {
                // Not there yet: read it again.
            }
        }
    }

    /// <summary>
    /// Saves what the browser showed and a replayable trace, for a failed test only (FR-019). It never throws,
    /// so a page that is already closed can't hide the real failure.
    /// </summary>
    private async Task KeepEvidenceAsync(TracedPage page)
    {
        var test = TestContext.Current;
        var name = $"{test.TestClass!.TestClassSimpleName}.{test.TestMethod!.MethodName}{(page == Main ? "" : $".{page.Label}")}";
        try
        {
            Directory.CreateDirectory(ShopFixture.EvidenceDirectory);
            var screenshot = Path.Combine(ShopFixture.EvidenceDirectory, $"{name}.png");
            await page.Page.ScreenshotAsync(new() { Path = screenshot, FullPage = true });
            test.TestOutputHelper?.WriteLine($"Screenshot: {screenshot}");
        }
        catch (Exception e)
        {
            test.TestOutputHelper?.WriteLine($"No screenshot of {page.Label}: {e.GetType().Name}");
        }

        if (!page.Tracing) return;

        // Redacted before it reaches its final place, so a trace with tokens is never left behind (research R6).
        var unredacted = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.zip");
        try
        {
            await page.Context.Tracing.StopAsync(new() { Path = unredacted });
            TraceRedactor.RedactZip(unredacted, []);
            var trace = Path.Combine(ShopFixture.EvidenceDirectory, $"{name}.zip");
            File.Move(unredacted, trace, overwrite: true);
            test.TestOutputHelper?.WriteLine($"Trace: npx playwright show-trace {trace}");
        }
        catch (Exception e)
        {
            test.TestOutputHelper?.WriteLine($"No trace of {page.Label}: {e.GetType().Name}");
        }
        finally
        {
            File.Delete(unredacted);
        }
    }

    private async Task<TracedPage> NewPageAsync(string label)
    {
        var context = await Fixture.Browser.NewContextAsync(new()
        {
            BaseURL = Fixture.WebUrl,
            ViewportSize = new() { Width = 1280, Height = 800 },
        });
        context.SetDefaultTimeout(DefaultTimeout);
        return new TracedPage(label, context, await context.NewPageAsync());
    }

    private static async Task StartTracingAsync(TracedPage page)
    {
        if (page.Tracing) return;
        await page.Context.Tracing.StartAsync(new() { Screenshots = true, Snapshots = true, Sources = true });
        page.Tracing = true;
    }

    private sealed class TracedPage(string label, IBrowserContext context, IPage page)
    {
        public string Label { get; } = label;

        public IBrowserContext Context { get; } = context;

        public IPage Page { get; } = page;

        public bool Tracing { get; set; }
    }
}
