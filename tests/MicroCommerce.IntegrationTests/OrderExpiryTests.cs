using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace MicroCommerce.IntegrationTests;

/// <summary>
/// An Order through the real AppHost is cancelled by its own Temporal timer and gives its stock back, even
/// when Checkout restarts while it waits (008 User Story 3, SC-004). A payment confirmed after that is refunded by
/// Payment, which the workflow told to close it (043). The Buyer is told of both, once each (019). The fixture shortens the payment window to a few seconds.
/// </summary>
public class OrderExpiryTests(AppHostFixture fixture)
{
    private sealed record Node(Guid Id, string Name, List<Node> Children);

    private sealed record Product(Guid Id, int Version);

    private sealed record Stock(Guid ProductId, int Availability);

    private sealed record Cart(long Total);

    private sealed record Refund(long Amount, string Cause, DateTimeOffset? CompletedAt);

    private sealed record Order(Guid Id, string Status, long Total, DateTimeOffset ExpiresAt);

    private sealed record Payment(DateTimeOffset? PaidAt, List<Refund> Refunds);

    private sealed record Attempt(Guid AttemptId);

    private sealed record Notification(string Kind, string Link);

    private sealed record NotificationPage(List<Notification> Items);

    private sealed record Mailbox(string Address);

    private sealed record Email(string Subject, List<Mailbox> To);

    private sealed record Inbox(List<Email> Messages);

    [Fact]
    public async Task After_a_restart_an_unpaid_order_is_cancelled_its_stock_returns_and_late_money_is_refunded()
    {
        var ct = TestContext.Current.CancellationToken;
        var admin = await fixture.AdminTokenAsync(ct);
        var buyer = await fixture.BuyerTokenAsync(ct);
        var tree = (await fixture.CatalogClient.GetFromJsonAsync<List<Node>>("/api/shop/categories", ct))!;
        var product = await SendAsync<Product>(HttpMethod.Post, "/api/admin/products", admin, new
        {
            name = "Expiring mug",
            categoryId = tree.Single(c => c.Name == "Home").Children.Single(c => c.Name == "Kitchen").Id,
            price = 120_000,
        }, HttpStatusCode.Created);
        await SendAsync<Product>(HttpMethod.Post, $"/api/admin/products/{product.Id}/publish", admin, new { version = product.Version }, HttpStatusCode.OK);
        await SendAsync<Stock>(HttpMethod.Put, $"/api/admin/stock/{product.Id}", admin, new { stock = 1, version = 0 }, HttpStatusCode.OK);

        var cart = await SendAsync<Cart>(HttpMethod.Post, "/api/cart/lines", buyer, new { productId = product.Id, quantity = 1 }, HttpStatusCode.OK);
        var order = await SendAsync<Order>(HttpMethod.Post, "/api/orders", buyer, new
        {
            deliveryAddress = new { recipientName = "Bea Buyer", phone = "0901234567", street = "12 Lê Lợi", ward = "Bến Thành", province = "Hồ Chí Minh" },
            expectedTotal = cart.Total,
        }, HttpStatusCode.Created);
        order.Status.ShouldBe("AwaitingPayment");
        (await AvailabilityAsync()).ShouldBe(0);

        // Approved in time, but confirmed only after the payment window.
        using var payments = fixture.App.CreateHttpClient("payment", "http");
        await PaymentAsync();
        using var start = Request(HttpMethod.Post, $"/api/payments/{order.Id}/attempts", buyer);
        var started = await payments.SendAsync(start, ct);
        started.StatusCode.ShouldBe(HttpStatusCode.Created, await started.Content.ReadAsStringAsync(ct));
        var attempt = (await started.Content.ReadFromJsonAsync<Attempt>(JsonSerializerOptions.Web, ct))!;
        var decided = await payments.PostAsJsonAsync($"/api/simulated-provider/payments/{attempt.AttemptId}/decision",
            new { approve = true, delaySeconds = 2 * (int)AppHostFixture.PaymentWindow.TotalSeconds, times = 2 }, ct);
        decided.StatusCode.ShouldBe(HttpStatusCode.NoContent);

        var restart = await fixture.App.ResourceCommands.ExecuteCommandAsync("checkout", KnownResourceCommands.RestartCommand, ct);
        restart.Success.ShouldBeTrue(restart.Message);
        await fixture.App.ResourceNotifications.WaitForResourceHealthyAsync("checkout", ct);

        var deadline = order.ExpiresAt + TimeSpan.FromSeconds(30);
        while (order.Status == "AwaitingPayment" || await AvailabilityAsync() == 0)
        {
            DateTimeOffset.UtcNow.ShouldBeLessThan(deadline, "The Order should be cancelled within 30 seconds of its payment window.");
            await Task.Delay(250, ct);
            order = await SendAsync<Order>(HttpMethod.Get, $"/api/orders/{order.Id}", buyer, null, HttpStatusCode.OK);
        }

        order.Status.ShouldBe("Cancelled");
        (await AvailabilityAsync()).ShouldBe(1);

        var refundedBy = DateTimeOffset.UtcNow.AddSeconds(60);
        var payment = await PaymentAsync();
        while (payment.Refunds.All(r => r.CompletedAt is null))
        {
            DateTimeOffset.UtcNow.ShouldBeLessThan(refundedBy, "The late payment should be refunded.");
            await Task.Delay(250, ct);
            payment = await PaymentAsync();
        }

        payment.PaidAt.ShouldBeNull();
        var refund = payment.Refunds.ShouldHaveSingleItem();
        (refund.Amount, refund.Cause).ShouldBe((order.Total, "TooLate"));
        order = await SendAsync<Order>(HttpMethod.Get, $"/api/orders/{order.Id}", buyer, null, HttpStatusCode.OK);
        order.Status.ShouldBe("Cancelled");

        // The Go service learns of both through the real Dapr sidecars, and finds the address in the real Keycloak.
        await fixture.App.ResourceNotifications.WaitForResourceHealthyAsync("notifications", ct);
        using var notifications = fixture.App.CreateHttpClient("notifications", "http");
        using var mailpit = fixture.App.CreateHttpClient("mailpit", "http");
        var toldBy = DateTimeOffset.UtcNow.AddSeconds(60);
        List<string> kinds;
        List<Email> emails;
        while (true)
        {
            using var request = Request(HttpMethod.Get, "/api/notifications?pageSize=100", buyer);
            var response = await notifications.SendAsync(request, ct);
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            var page = (await response.Content.ReadFromJsonAsync<NotificationPage>(JsonSerializerOptions.Web, ct))!;
            kinds = [.. page.Items.Where(n => n.Link == $"/orders/{order.Id}").Select(n => n.Kind)];
            emails = [.. (await mailpit.GetFromJsonAsync<Inbox>("/api/v1/messages", ct))!.Messages.Where(m => m.To.Any(to => to.Address == "buyer@micro-commerce.test"))];
            if (kinds.Contains("order-cancelled") && kinds.Contains("refund-completed") && emails.Any(e => e.Subject.Contains("Refund", StringComparison.OrdinalIgnoreCase))) break;
            DateTimeOffset.UtcNow.ShouldBeLessThan(toldBy, "The Buyer should be told that the Order was cancelled and its money came back.");
            await Task.Delay(250, ct);
        }

        kinds.Count(k => k == "order-cancelled").ShouldBe(1);
        kinds.Count(k => k == "refund-completed").ShouldBe(1);
        emails.Count(e => e.Subject.Contains("Refund", StringComparison.OrdinalIgnoreCase)).ShouldBe(1);

        async Task<int> AvailabilityAsync() =>
            (await fixture.InventoryClient.GetFromJsonAsync<List<Stock>>($"/api/availability?productIds={product.Id}", ct))!.Single().Availability;

        // The workflow tells Payment of the Order a moment after it was placed.
        async Task<Payment> PaymentAsync()
        {
            while (true)
            {
                using var request = Request(HttpMethod.Get, $"/api/payments/{order.Id}", buyer);
                var response = await payments.SendAsync(request, ct);
                if (response.StatusCode == HttpStatusCode.OK) return (await response.Content.ReadFromJsonAsync<Payment>(JsonSerializerOptions.Web, ct))!;
                response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
                DateTimeOffset.UtcNow.ShouldBeLessThan(order.ExpiresAt, "Payment never heard of the Order.");
                await Task.Delay(100, ct);
            }
        }

        static HttpRequestMessage Request(HttpMethod method, string url, string token)
        {
            var request = new HttpRequestMessage(method, url);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return request;
        }

        async Task<T> SendAsync<T>(HttpMethod method, string url, string token, object? body, HttpStatusCode expected)
        {
            using var request = Request(method, url, token);
            if (body is not null) request.Content = JsonContent.Create(body, options: JsonSerializerOptions.Web);
            var response = await ServiceOf(url).SendAsync(request, ct);
            response.StatusCode.ShouldBe(expected, await response.Content.ReadAsStringAsync(ct));
            return (await response.Content.ReadFromJsonAsync<T>(JsonSerializerOptions.Web, ct))!;
        }
    }

    private HttpClient ServiceOf(string url)
    {
        if (url.StartsWith("/api/admin/products", StringComparison.Ordinal)) return fixture.CatalogClient;
        if (url.StartsWith("/api/admin/stock", StringComparison.Ordinal)) return fixture.InventoryClient;
        return url.StartsWith("/api/orders", StringComparison.Ordinal) ? fixture.CheckoutClient : fixture.CartClient;
    }
}
