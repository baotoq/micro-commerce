using MicroCommerce.ApiService.Features.Accounts;
using MicroCommerce.ApiService.Infrastructure.Mapping;
using MicroCommerce.Domain.SharedKernel;

namespace MicroCommerce.UnitTests.Infrastructure;

/// <summary>The build proves that every mapping is complete; these prove that the values are right (research R3).</summary>
public class ResponseMapperTests
{
    [Fact]
    public void An_account_maps_to_its_response_with_its_merchant()
    {
        var accountId = Guid.NewGuid();
        var merchant = new MerchantSummary(Guid.NewGuid(), "Shop");
        var account = new CurrentAccount(AccountId.From(accountId), "An", "an@example.com", IsPlatformOperator: true);

        account.ToResponse(merchant).ShouldBe(new MeResponse(accountId, "An", "an@example.com", true, merchant));
    }

    [Fact]
    public void An_account_without_an_email_or_a_merchant_maps_them_to_null()
    {
        var accountId = Guid.NewGuid();
        var account = new CurrentAccount(AccountId.From(accountId), "An", Email: null, IsPlatformOperator: false);

        account.ToResponse(merchant: null).ShouldBe(new MeResponse(accountId, "An", null, false));
    }
}
