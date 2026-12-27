using MicroCommerce.ApiService.Features.Accounts;
using MicroCommerce.ApiService.Features.Diagnostics;
using MicroCommerce.ApiService.Infrastructure.Mapping;
using MicroCommerce.Domain.Diagnostics;
using MicroCommerce.Domain.SharedKernel;

namespace MicroCommerce.UnitTests.Infrastructure;

/// <summary>The build proves that every mapping is complete; these prove that the values are right (research R3).</summary>
public class ResponseMapperTests
{
    private static readonly DateTimeOffset Now = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero);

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

    [Fact]
    public void A_running_process_maps_to_its_response()
    {
        var id = Guid.NewGuid();
        var process = SampleProcess.Start(SampleProcessId.From(id), TimeSpan.FromSeconds(90), Now);

        process.ToResponse(completionEventReceivedAt: null)
            .ShouldBe(new SampleProcessResponse(id, "Running", 90, Now, null, null));
    }

    [Fact]
    public void A_completed_process_maps_its_completion_and_the_receipt_of_its_event()
    {
        var id = Guid.NewGuid();
        var completedAt = Now.AddSeconds(90);
        var receivedAt = completedAt.AddSeconds(1);
        var process = SampleProcess.Start(SampleProcessId.From(id), TimeSpan.FromSeconds(90), Now);
        process.Complete(completedAt);

        process.ToResponse(receivedAt)
            .ShouldBe(new SampleProcessResponse(id, "Completed", 90, Now, completedAt, receivedAt));
    }
}
