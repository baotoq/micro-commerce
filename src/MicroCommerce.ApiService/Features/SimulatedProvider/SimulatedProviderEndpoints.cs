using FastEndpoints;
using FluentValidation;
using MicroCommerce.ApiService.Infrastructure;
using Temporalio.Client;
using Temporalio.Exceptions;

namespace MicroCommerce.ApiService.Features.SimulatedProvider;

/// <summary>
/// What the simulated provider's page calls. Public, as a real provider's page is: whoever has the attempt's
/// ID can decide it, and only its Buyer gets that. Not registered unless the simulated provider is on.
/// </summary>
public sealed class SimulatedProviderGroup : Group
{
    public const string Tag = "simulated-provider";

    public SimulatedProviderGroup() => Configure("simulated-provider", ep =>
    {
        ep.AllowAnonymous();
        ep.Tags(Tag);
    });
}

public sealed record GetSimulatedPaymentRequest(Guid Id);

public sealed class GetSimulatedPaymentEndpoint(ITemporalClient temporal) : Endpoint<GetSimulatedPaymentRequest, SimulatedPaymentState>
{
    public override void Configure()
    {
        Get("/payments/{id}");
        Group<SimulatedProviderGroup>();
        Summary(s =>
        {
            s.Summary = "One payment at the simulated provider";
            s.Responses[404] = "No such payment.";
        });
    }

    public override async Task HandleAsync(GetSimulatedPaymentRequest req, CancellationToken ct)
    {
        if (await temporal.FindSimulatedPaymentAsync(req.Id, ct) is { } payment) await Send.OkAsync(payment, ct);
        else await Send.NotFoundAsync(ct);
    }
}

public sealed record DecideSimulatedPaymentRequest(Guid Id, bool Approve, int DelaySeconds = 0, int Times = 1);

public sealed class DecideSimulatedPaymentValidator : Validator<DecideSimulatedPaymentRequest>
{
    public DecideSimulatedPaymentValidator()
    {
        RuleFor(x => x.DelaySeconds).InclusiveBetween(0, 3600).WithMessage("delaySeconds must be 0 to 3600.");
        RuleFor(x => x.Times).InclusiveBetween(1, 10).WithMessage("times must be 1 to 10.");
    }
}

public sealed class DecideSimulatedPaymentEndpoint(ITemporalClient temporal) : Endpoint<DecideSimulatedPaymentRequest>
{
    public override void Configure()
    {
        Post("/payments/{id}/decision");
        Group<SimulatedProviderGroup>();
        Summary(s =>
        {
            s.Summary = "Approve or decline a payment, and choose when and how often to confirm it";
            s.Responses[204] = "Decided. The confirmation follows on its own.";
            s.Responses[400] = "delaySeconds or times is out of range.";
            s.Responses[404] = "No such payment.";
            s.Responses[409] = "simulated-payment-decided: it was decided or closed before.";
        });
    }

    public override async Task HandleAsync(DecideSimulatedPaymentRequest req, CancellationToken ct)
    {
        var payment = await temporal.FindSimulatedPaymentAsync(req.Id, ct);
        if (payment is null)
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        if (payment.Status != SimulatedPaymentStatus.Open || !await TryDecideAsync(req, ct))
        {
            await Send.ResultAsync(Problems.Conflict(Problems.SimulatedPaymentDecided));
            return;
        }

        await Send.NoContentAsync(ct);
    }

    /// <summary>Returns false when another decision came first.</summary>
    private async Task<bool> TryDecideAsync(DecideSimulatedPaymentRequest req, CancellationToken ct)
    {
        try
        {
            await temporal.GetWorkflowHandle<SimulatedPaymentWorkflow>(SimulatedPaymentWorkflow.WorkflowId(req.Id))
                .ExecuteUpdateAsync(wf => wf.DecideAsync(new SimulatedDecision(req.Approve, req.DelaySeconds, req.Times)),
                    new() { Rpc = new RpcOptions { CancellationToken = ct } });
            return true;
        }
        catch (Exception e) when (e is WorkflowUpdateFailedException or RpcException { Code: RpcException.StatusCode.NotFound })
        {
            return false;
        }
    }
}

internal static class SimulatedPayments
{
    /// <summary>Null when there is no such payment.</summary>
    public static async Task<SimulatedPaymentState?> FindSimulatedPaymentAsync(this ITemporalClient temporal, Guid id, CancellationToken ct)
    {
        try
        {
            return await temporal.GetWorkflowHandle<SimulatedPaymentWorkflow>(SimulatedPaymentWorkflow.WorkflowId(id))
                .QueryAsync(wf => wf.State, new() { Rpc = new RpcOptions { CancellationToken = ct } });
        }
        catch (RpcException e) when (e.Code == RpcException.StatusCode.NotFound)
        {
            return null;
        }
    }
}
