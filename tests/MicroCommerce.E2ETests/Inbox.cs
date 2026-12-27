using System.Net.Http.Json;
using System.Text.Json;

namespace MicroCommerce.E2ETests;

/// <summary>Reads the emails that Mailpit caught for an Account (019).</summary>
public static class Inbox
{
    // SC-002: an email is handed over within 1 minute.
    private static readonly TimeSpan Patience = TimeSpan.FromMinutes(1);

    public sealed record Email(string Id, string Subject, string Snippet);

    private sealed record Found(List<Email> Messages);

    public static async Task<List<Email>> EmailsToAsync(this MarketplaceFixture fixture, TestAccount account, CancellationToken ct)
    {
        var query = Uri.EscapeDataString($"to:\"{account.Email}\"");
        return (await fixture.MailpitClient.GetFromJsonAsync<Found>($"/api/v1/search?query={query}", JsonSerializerOptions.Web, ct))!.Messages;
    }

    /// <summary>Waits for the Account's first email.</summary>
    public static async Task<Email> FirstEmailToAsync(this MarketplaceFixture fixture, TestAccount account, CancellationToken ct)
    {
        var deadline = DateTimeOffset.UtcNow + Patience;
        while (true)
        {
            if ((await fixture.EmailsToAsync(account, ct)).LastOrDefault() is { } email) return email;
            DateTimeOffset.UtcNow.ShouldBeLessThan(deadline, $"No email reached {account} in time.");
            await Task.Delay(250, ct);
        }
    }

    /// <summary>The page on which Mailpit shows an email as its reader would see it.</summary>
    public static string EmailPage(this MarketplaceFixture fixture, Email email) =>
        new Uri(fixture.MailpitClient.BaseAddress!, $"/view/{email.Id}.html").ToString();
}
