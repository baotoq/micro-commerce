using System.Net;

namespace MicroCommerce.Carts.Tests;

/// <summary>Whose token counts. Every C# service checks it the same way.</summary>
public class SignInTests(CartFixture app) : TestBase<CartFixture>
{
    [Fact]
    public async Task A_valid_token_signs_its_account_in() =>
        (await StatusOfAsync(TestIdentity.TokenFor(TestActor.Buyer()))).ShouldBe(HttpStatusCode.OK);

    [Fact]
    public async Task An_expired_token_is_refused() =>
        // Well past the default five-minute clock skew.
        (await StatusOfAsync(TestIdentity.TokenFor(TestActor.Buyer(), expires: DateTime.UtcNow.AddHours(-1)))).ShouldBe(HttpStatusCode.Unauthorized);

    [Fact]
    public async Task A_token_signed_with_another_key_is_refused() =>
        (await StatusOfAsync(TestIdentity.TokenFor(TestActor.Buyer(), signingKey: TestIdentity.NewKey()))).ShouldBe(HttpStatusCode.Unauthorized);

    [Fact]
    public async Task A_token_for_another_audience_is_refused() =>
        (await StatusOfAsync(TestIdentity.TokenFor(TestActor.Buyer(), audience: "other"))).ShouldBe(HttpStatusCode.Unauthorized);

    [Fact]
    public async Task A_token_whose_subject_is_no_account_is_refused() =>
        (await StatusOfAsync(TestIdentity.TokenFor(TestActor.Buyer() with { Subject = "not-a-uuid" }))).ShouldBe(HttpStatusCode.Unauthorized);

    [Fact]
    public async Task A_tampered_token_is_refused()
    {
        var parts = TestIdentity.TokenFor(TestActor.Buyer()).Split('.');
        var otherPayload = TestIdentity.TokenFor(TestActor.Buyer()).Split('.')[1];

        (await StatusOfAsync(string.Join('.', parts[0], otherPayload, parts[2]))).ShouldBe(HttpStatusCode.Unauthorized);
    }

    private async Task<HttpStatusCode> StatusOfAsync(string token) =>
        (await app.ClientFor(token).GetAsync("/api/cart", TestContext.Current.CancellationToken)).StatusCode;
}
