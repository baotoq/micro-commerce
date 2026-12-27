using MicroCommerce.ApiService.Features.Buying.Payments;
using MicroCommerce.Domain.Buying;
using MicroCommerce.Domain.Catalog;
using Temporalio.Api.Enums.V1;
using Temporalio.Client;
using Temporalio.Exceptions;

namespace MicroCommerce.ApiService.Features.SimulatedProvider;

public sealed class SimulatedProviderOptions
{
    public const string Section = "SimulatedProvider";

    /// <summary>Where this app listens: the simulated provider confirms over HTTP, as a real one would.</summary>
    public string ConfirmationUrl { get; set; } = "http://localhost:5455";
}

/// <summary>
/// A payment provider that moves no real money, for development and tests only (009 FR-013). It keeps its
/// payments and refunds in Temporal, so they survive restarts, and it never touches the Marketplace's data.
/// </summary>
public sealed class SimulatedPaymentProvider(ITemporalClient temporal) : IPaymentProvider
{
    public const string TaskQueue = "simulated-provider";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    public async Task<string> StartAsync(PaymentRequest request, CancellationToken ct)
    {
        try
        {
            await temporal.StartWorkflowAsync(
                (SimulatedPaymentWorkflow wf) => wf.RunAsync(new SimulatedPayment(request.AttemptId.Value, request.Amount.Value, request.ReturnPath)),
                new WorkflowOptions(SimulatedPaymentWorkflow.WorkflowId(request.AttemptId.Value), TaskQueue)
                {
                    Rpc = new RpcOptions { CancellationToken = ct, Timeout = Timeout },
                });
        }
        catch (RpcException e)
        {
            throw new PaymentProviderUnavailableException("The simulated payment provider can't be reached.", e);
        }

        return $"/simulated-provider/{request.AttemptId.Value}";
    }

    public async Task RefundAsync(RefundId id, PaymentAttemptId attemptId, Money amount, CancellationToken ct)
    {
        try
        {
            await temporal.StartWorkflowAsync(
                (SimulatedRefundWorkflow wf) => wf.RunAsync(new SimulatedRefund(attemptId.Value, amount.Value)),
                new WorkflowOptions(SimulatedRefundWorkflow.WorkflowId(id.Value), TaskQueue)
                {
                    IdReusePolicy = WorkflowIdReusePolicy.RejectDuplicate,
                    Rpc = new RpcOptions { CancellationToken = ct, Timeout = Timeout },
                });
        }
        catch (WorkflowAlreadyStartedException)
        {
            // The same Refund again: it was already paid.
        }
    }
}
