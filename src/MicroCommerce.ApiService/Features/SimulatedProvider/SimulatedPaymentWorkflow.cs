using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using MicroCommerce.ApiService.Features.Buying.Payments;
using Microsoft.Extensions.Options;
using Temporalio.Activities;
using Temporalio.Common;
using Temporalio.Exceptions;
using Temporalio.Workflows;

namespace MicroCommerce.ApiService.Features.SimulatedProvider;

public sealed record SimulatedPayment(Guid AttemptId, long Amount, string ReturnPath);

/// <summary>What to do with a payment: when to confirm it and how many times (009 FR-013).</summary>
public sealed record SimulatedDecision(bool Approve, int DelaySeconds, int Times);

public sealed record SimulatedPaymentState(Guid AttemptId, long Amount, string ReturnPath, SimulatedPaymentStatus Status);

[JsonConverter(typeof(JsonStringEnumConverter<SimulatedPaymentStatus>))]
public enum SimulatedPaymentStatus
{
    Open,
    Approved,
    Declined,

    /// <summary>Nobody decided in time.</summary>
    Closed,
}

/// <summary>One payment at the simulated provider: it waits for a decision, then confirms it to the Marketplace.</summary>
[Workflow]
public sealed class SimulatedPaymentWorkflow
{
    /// <summary>Longer than the payment window, so that a Buyer can pay too late.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(1);

    // Like a real provider, it repeats a confirmation that wasn't accepted, but not for ever.
    private static readonly ActivityOptions Activity = new()
    {
        StartToCloseTimeout = TimeSpan.FromMinutes(1),
        ScheduleToCloseTimeout = TimeSpan.FromDays(1),
        RetryPolicy = new RetryPolicy { MaximumInterval = TimeSpan.FromSeconds(10) },
    };

    private readonly SimulatedPayment _payment;
    private SimulatedDecision? _decision;
    private bool _closed;

    [WorkflowInit]
    public SimulatedPaymentWorkflow(SimulatedPayment payment) => _payment = payment;

    public static string WorkflowId(Guid attemptId) => $"simulated-payment-{attemptId}";

    [WorkflowQuery]
    public SimulatedPaymentState State => new(_payment.AttemptId, _payment.Amount, _payment.ReturnPath, Status);

    private SimulatedPaymentStatus Status => _decision switch
    {
        { Approve: true } => SimulatedPaymentStatus.Approved,
        { Approve: false } => SimulatedPaymentStatus.Declined,
        null => _closed ? SimulatedPaymentStatus.Closed : SimulatedPaymentStatus.Open,
    };

    [WorkflowRun]
    public async Task RunAsync(SimulatedPayment payment)
    {
        if (!await Workflow.WaitConditionAsync(() => _decision is not null, Lifetime))
        {
            _closed = true;
            return;
        }

        var decision = _decision!;
        if (decision.DelaySeconds > 0) await Workflow.DelayAsync(TimeSpan.FromSeconds(decision.DelaySeconds));
        var confirmation = new PaymentConfirmation(payment.AttemptId, decision.Approve ? PaymentResult.Approved : PaymentResult.Declined, payment.Amount);
        for (var i = 0; i < decision.Times; i++)
            await Workflow.ExecuteActivityAsync((SimulatedProviderActivities a) => a.SendConfirmationAsync(confirmation), Activity);
    }

    [WorkflowUpdate]
    public Task DecideAsync(SimulatedDecision decision)
    {
        _decision = decision;
        return Task.CompletedTask;
    }

    [WorkflowUpdateValidator(nameof(DecideAsync))]
    public void ValidateDecide(SimulatedDecision decision)
    {
        if (Status != SimulatedPaymentStatus.Open) throw new ApplicationFailureException("This payment was already decided.");
    }
}

public sealed record SimulatedRefund(Guid AttemptId, long Amount);

/// <summary>A refund at the simulated provider. Existing is all it has to do: its ID makes the refund happen once.</summary>
[Workflow]
public sealed class SimulatedRefundWorkflow
{
    public static string WorkflowId(Guid refundId) => $"simulated-refund-{refundId}";

    [WorkflowRun]
    public Task<long> RunAsync(SimulatedRefund refund) => Task.FromResult(refund.Amount);
}

public sealed class SimulatedProviderActivities(IHttpClientFactory http, IOptions<SimulatedProviderOptions> provider, IOptions<PaymentsOptions> payments)
{
    public const string HttpClientName = "simulated-provider";

    [Activity]
    public async Task SendConfirmationAsync(PaymentConfirmation confirmation)
    {
        var ct = ActivityExecutionContext.Current.CancellationToken;
        var body = JsonSerializer.Serialize(confirmation, JsonSerializerOptions.Web);
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(new Uri(provider.Value.ConfirmationUrl), "/api/payments/confirmations"))
        {
            Content = new StringContent(body, Encoding.UTF8, "text/plain"),
        };
        request.Headers.Add(ConfirmationSignature.Header, ConfirmationSignature.Sign(body, payments.Value.ConfirmationKey));
        using var response = await http.CreateClient(HttpClientName).SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
    }
}
