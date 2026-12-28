using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace MicroCommerce.IntegrationTests;

/// <summary>
/// An Order through the real AppHost is cancelled by its own Temporal timer and gives its stock back, even
/// when Checkout restarts while it waits (008 User Story 3, SC-004). A payment confirmed after that is refunded by
/// Payment, which the workflow told to close it (043). The Buyer is told of both, once each (019). The fixture shortens the
/// payment window to half a minute.
/// </summary>
public class OrderExpiryTests(AppHostFixture fixture)
{
    private sealed record Notification(string Id, string Kind, string Link);

    private sealed record NotificationPage(List<Notification> Items);

    private sealed record Email(string MessageID);

    private sealed record Inbox(List<Email> Messages);

    [Fact]
    public async Task After_a_restart_an_unpaid_order_is_cancelled_its_stock_returns_and_late_money_is_refunded()
    {
        var ct = TestContext.Current.CancellationToken;
        var purchase = await Purchase.BeginAsync(fixture, stock: 1, ct);
        await purchase.PlaceAsync();
        (await purchase.StockAsync()).ShouldBe(new(Stock: 1, Reserved: 1));

        // Approved in time, but confirmed only after the payment window.
        await purchase.PayAsync(confirmedAfter: 2 * AppHostFixture.PaymentWindow, confirmations: 2);

        var restart = await fixture.App.ResourceCommands.ExecuteCommandAsync("checkout", KnownResourceCommands.RestartCommand, ct);
        restart.Success.ShouldBeTrue(restart.Message);
        await fixture.App.ResourceNotifications.WaitForResourceHealthyAsync("checkout", ct);

        await purchase.BecomesAsync("Cancelled", purchase.Placed.ExpiresAt - DateTimeOffset.UtcNow + TimeSpan.FromSeconds(30));
        await purchase.StockBecomesAsync(stock: 1, reserved: 0, TimeSpan.FromSeconds(30));

        await purchase.IsRefundedAsync("TooLate");
        (await purchase.PaymentAsync()).PaidAt.ShouldBeNull();
        (await purchase.OrderAsync()).Status.ShouldBe("Cancelled");

        // The Go service learns of both through the real Dapr sidecars, and finds the address in the real Keycloak.
        await fixture.App.ResourceNotifications.WaitForResourceHealthyAsync("notifications", ct);
        using var notifications = fixture.App.CreateHttpClient("notifications", "http");
        using var mailpit = fixture.App.CreateHttpClient("mailpit", "http");
        var toldBy = DateTimeOffset.UtcNow.AddSeconds(60);
        List<string> kinds;
        int refundEmails;
        while (true)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/notifications?pageSize=100");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", purchase.BuyerToken);
            var response = await notifications.SendAsync(request, ct);
            response.StatusCode.ShouldBe(HttpStatusCode.OK);
            var page = (await response.Content.ReadFromJsonAsync<NotificationPage>(JsonSerializerOptions.Web, ct))!;
            var told = page.Items.Where(n => n.Link == $"/orders/{purchase.Placed.Id}").ToList();
            kinds = [.. told.Select(n => n.Kind)];
            // An email carries its Notification's ID. The other tests' Orders are the same Buyer's, and one may be refunded too.
            var refunds = told.Where(n => n.Kind == "refund-completed").Select(n => $"notification-{n.Id}@micro-commerce").ToList();
            var inbox = (await mailpit.GetFromJsonAsync<Inbox>("/api/v1/messages", ct))!;
            refundEmails = inbox.Messages.Count(m => refunds.Contains(m.MessageID));
            if (kinds.Contains("order-cancelled") && refundEmails > 0) break;
            DateTimeOffset.UtcNow.ShouldBeLessThan(toldBy, "The Buyer should be told that the Order was cancelled and its money came back.");
            await Task.Delay(250, ct);
        }

        kinds.Count(k => k == "order-cancelled").ShouldBe(1);
        kinds.Count(k => k == "refund-completed").ShouldBe(1);
        refundEmails.ShouldBe(1);
    }
}
