namespace MicroCommerce.E2ETests;

/// <summary>The Checkout page's Delivery Address, filled in as a Buyer would.</summary>
public static class CheckoutForm
{
    public static async Task FillDeliveryAddressAsync(this IPage page)
    {
        await page.GetByLabel("Recipient name").FillAsync("Bea Buyer");
        await page.GetByLabel("Phone").FillAsync("0901234567");
        await page.GetByLabel("Street").FillAsync("12 Lê Lợi");
        await page.GetByLabel("Ward").FillAsync("Bến Thành");
        await page.GetByLabel("Province").SelectOptionAsync("Hồ Chí Minh");
    }

    public static Task PlaceCheckoutAsync(this IPage page) =>
        page.GetByRole(AriaRole.Button, new() { Name = "Place Checkout" }).ClickAsync();
}
