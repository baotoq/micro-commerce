using MicroCommerce.ApiService.Features.Accounts;
using MicroCommerce.ApiService.Infrastructure.Mapping;
using MicroCommerce.Domain.SharedKernel;

namespace MicroCommerce.UnitTests.Infrastructure;

/// <summary>The build proves that every mapping is complete; these prove that the values are right (research R3).</summary>
public class ResponseMapperTests
{
    [Fact]
    public void An_account_maps_to_its_response()
    {
        var accountId = Guid.NewGuid();
        var account = new CurrentAccount(AccountId.From(accountId), "An", "an@example.com", IsAdmin: true);

        account.ToResponse().ShouldBe(new MeResponse(accountId, "An", "an@example.com", true));
    }

    [Fact]
    public void An_account_without_an_email_maps_it_to_null()
    {
        var accountId = Guid.NewGuid();
        var account = new CurrentAccount(AccountId.From(accountId), "An", Email: null, IsAdmin: false);

        account.ToResponse().ShouldBe(new MeResponse(accountId, "An", null, false));
    }
}
