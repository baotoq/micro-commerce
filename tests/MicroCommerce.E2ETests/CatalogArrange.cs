using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace MicroCommerce.E2ETests;

/// <summary>
/// Arranges Catalog data through the published API, so the browser only acts and checks (research R8).
/// Request shapes follow the integration tests' CatalogSmokeTests. Tokens are never put in messages.
/// </summary>
public static class CatalogArrange
{
    public sealed record OpenedMerchant(Guid MerchantId, string ShopName);

    public sealed record CreatedProduct(Guid Id, int Version, string Name);

    public sealed record VariantInput(string[] OptionValues, long Price, int Stock, int WeightGrams = 400);

    public sealed record OptionInput(string Name, string[] Values);

    private sealed record Node(Guid Id, string Name, List<Node> Children);

    private sealed record Versioned(Guid Id, int Version);

    private sealed record Merchant(Guid MerchantId);

    private sealed record StoredVariant(Guid Id, string[] OptionValues);

    private sealed record StoredProduct(Guid Id, List<StoredVariant> Variants);

    /// <summary>A fresh Account that owns a newly opened Merchant, and that Account's token.</summary>
    public sealed record SellingAccount(TestAccount Account, string Token, Guid MerchantId, string ShopName);

    public static async Task<SellingAccount> NewMerchantAsync(this MarketplaceFixture fixture, CancellationToken ct)
    {
        var account = await fixture.Accounts.CreateAsync("merchant", ct);
        var token = await fixture.Accounts.TokenAsync(account, ct);
        var merchant = await fixture.OpenMerchantAsync(token, ct);
        return new SellingAccount(account, token, merchant.MerchantId, merchant.ShopName);
    }

    /// <summary>A Published Product with one default Variant, unless Options and Variants are given.</summary>
    public static async Task<CreatedProduct> PublishedProductAsync(
        this MarketplaceFixture fixture,
        string token,
        string name,
        CancellationToken ct,
        VariantInput[]? variants = null,
        OptionInput[]? options = null,
        Guid? categoryId = null) =>
        await fixture.PublishAsync(token, await fixture.CreateProductAsync(token, name, options, variants, ct, categoryId), ct);

    /// <summary>
    /// A new top-level Category. A test that lists Products uses its own, so what other tests publish at the
    /// same time can't push them off the first page.
    /// </summary>
    public static async Task<NewCategory> CreateCategoryAsync(this MarketplaceFixture fixture, string prefix, CancellationToken ct)
    {
        var name = TestRun.Unique(prefix);
        var token = await fixture.Accounts.TokenAsync(fixture.Accounts.Operator, ct);
        var response = await fixture.SendAsync(HttpMethod.Post, "/api/ops/categories", token, new { name, parentId = (Guid?)null }, HttpStatusCode.Created, ct);
        return new NewCategory((await response.Content.ReadFromJsonAsync<Node>(JsonSerializerOptions.Web, ct))!.Id, name);
    }

    public sealed record NewCategory(Guid Id, string Name);

    public static async Task<OpenedMerchant> OpenMerchantAsync(this MarketplaceFixture fixture, string token, CancellationToken ct)
    {
        var shopName = TestRun.Unique("E2E Shop");
        var response = await SendAsync(fixture, HttpMethod.Post, "/api/me/merchant", token, new
        {
            shopName,
            description = "Created by the e2e suite",
            pickupAddress = new { street = "12 Le Loi", district = "District 1", province = "Ho Chi Minh City" },
        }, HttpStatusCode.Created, ct);
        var merchant = (await response.Content.ReadFromJsonAsync<Merchant>(JsonSerializerOptions.Web, ct))!;
        return new OpenedMerchant(merchant.MerchantId, shopName);
    }

    /// <summary>The starter tree's <c>Home › Kitchen</c> leaf.</summary>
    public static async Task<Guid> KitchenCategoryIdAsync(this MarketplaceFixture fixture, CancellationToken ct)
    {
        var tree = (await fixture.ApiClient.GetFromJsonAsync<List<Node>>("/api/marketplace/categories", ct))!;
        return tree.Single(c => c.Name == "Home").Children.Single(c => c.Name == "Kitchen").Id;
    }

    public static async Task<CreatedProduct> CreateProductAsync(
        this MarketplaceFixture fixture,
        string token,
        string name,
        OptionInput[]? options,
        VariantInput[]? variants,
        CancellationToken ct,
        Guid? categoryId = null)
    {
        var response = await SendAsync(fixture, HttpMethod.Post, "/api/merchant/products", token, new
        {
            name,
            description = "Created by the e2e suite",
            categoryId = categoryId ?? await fixture.KitchenCategoryIdAsync(ct),
            options = options ?? [],
            variants = variants ?? [new VariantInput([], 120_000, 5)],
        }, HttpStatusCode.Created, ct);
        var created = (await response.Content.ReadFromJsonAsync<Versioned>(JsonSerializerOptions.Web, ct))!;
        return new CreatedProduct(created.Id, created.Version, name);
    }

    public static async Task<CreatedProduct> UploadImageAsync(this MarketplaceFixture fixture, string token, CreatedProduct product, byte[] png, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/merchant/products/{product.Id}/images");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var file = new ByteArrayContent(png);
        file.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        request.Content = new MultipartFormDataContent { { file, "file", "e2e.png" } };

        var response = await fixture.ApiClient.SendAsync(request, ct);
        response.StatusCode.ShouldBe(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(ct));
        var updated = (await response.Content.ReadFromJsonAsync<Versioned>(JsonSerializerOptions.Web, ct))!;
        return product with { Version = updated.Version };
    }

    public static async Task<CreatedProduct> PublishAsync(this MarketplaceFixture fixture, string token, CreatedProduct product, CancellationToken ct)
    {
        var response = await SendAsync(fixture, HttpMethod.Post, $"/api/merchant/products/{product.Id}/publish", token,
            new { version = product.Version }, HttpStatusCode.OK, ct);
        var updated = (await response.Content.ReadFromJsonAsync<Versioned>(JsonSerializerOptions.Web, ct))!;
        return product with { Version = updated.Version };
    }

    public static async Task<CreatedProduct> UnpublishAsync(this MarketplaceFixture fixture, string token, CreatedProduct product, CancellationToken ct)
    {
        var response = await SendAsync(fixture, HttpMethod.Post, $"/api/merchant/products/{product.Id}/unpublish", token,
            new { version = product.Version }, HttpStatusCode.OK, ct);
        return product with { Version = (await response.Content.ReadFromJsonAsync<Versioned>(JsonSerializerOptions.Web, ct))!.Version };
    }

    /// <summary>The Merchant edits a Product without Options: its name and its default Variant.</summary>
    public static async Task<CreatedProduct> EditAsync(
        this MarketplaceFixture fixture, string token, CreatedProduct product, string name, VariantInput variant, CancellationToken ct)
    {
        var response = await SendAsync(fixture, HttpMethod.Put, $"/api/merchant/products/{product.Id}", token, new
        {
            name,
            description = "Created by the e2e suite",
            categoryId = await fixture.KitchenCategoryIdAsync(ct),
            options = Array.Empty<OptionInput>(),
            variants = new[] { variant },
            version = product.Version,
        }, HttpStatusCode.OK, ct);
        return new CreatedProduct(product.Id, (await response.Content.ReadFromJsonAsync<Versioned>(JsonSerializerOptions.Web, ct))!.Version, name);
    }

    /// <summary>A Flash Sale of a Product's default Variant that starts now.</summary>
    public static async Task ScheduleFlashSaleAsync(
        this MarketplaceFixture fixture, string token, CreatedProduct product, long price, int units, TimeSpan duration, CancellationToken ct, int? limitPerAccount = null)
    {
        var now = DateTimeOffset.UtcNow;
        await SendAsync(fixture, HttpMethod.Post, "/api/merchant/flash-sales", token, new
        {
            startsAt = now,
            endsAt = now + duration,
            limitPerAccount,
            offers = new[] { new { variantId = await fixture.VariantIdAsync(product, ct), price, units } },
        }, HttpStatusCode.Created, ct);
    }

    /// <summary>The Variant with exactly these Option values; the default one when there are none.</summary>
    public static async Task<Guid> VariantIdAsync(this MarketplaceFixture fixture, CreatedProduct product, CancellationToken ct, params string[] optionValues)
    {
        var stored = (await fixture.ApiClient.GetFromJsonAsync<StoredProduct>($"/api/marketplace/products/{product.Id}", ct))!;
        return stored.Variants.Single(v => v.OptionValues.SequenceEqual(optionValues)).Id;
    }

    /// <summary>A Voucher that takes off an amount and runs for an hour.</summary>
    public static Task CreateVoucherAsync(
        this MarketplaceFixture fixture, string token, string code, long discountAmount, int totalUses, CancellationToken ct) =>
        SendAsync(fixture, HttpMethod.Post, "/api/merchant/vouchers", token, new
        {
            code,
            discountAmount,
            startsAt = DateTimeOffset.UtcNow.AddMinutes(-1),
            endsAt = DateTimeOffset.UtcNow.AddHours(1),
            totalUses,
        }, HttpStatusCode.Created, ct);

    /// <summary>A Platform Operator removes the Product from the Marketplace.</summary>
    public static Task RemoveAsync(this MarketplaceFixture fixture, string operatorToken, CreatedProduct product, CancellationToken ct) =>
        SendAsync(fixture, HttpMethod.Post, $"/api/ops/products/{product.Id}/remove", operatorToken, null, HttpStatusCode.OK, ct);

    internal static async Task<HttpResponseMessage> SendAsync(
        this MarketplaceFixture fixture,
        HttpMethod method,
        string url,
        string token,
        object? body,
        HttpStatusCode expected,
        CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, url);
        if (body is not null) request.Content = JsonContent.Create(body, options: JsonSerializerOptions.Web);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var response = await fixture.ApiClient.SendAsync(request, ct);
        response.StatusCode.ShouldBe(expected, $"{method} {url}: {await response.Content.ReadAsStringAsync(ct)}");
        return response;
    }
}
