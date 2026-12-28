using MicroCommerce.ApiService.Features.Catalog;
using MicroCommerce.Domain.Buying;
using MicroCommerce.Domain.SharedKernel;
using Microsoft.Extensions.Options;
using Temporalio.Client;
using Temporalio.Exceptions;

namespace MicroCommerce.ApiService.Features.Buying;

/// <summary>
/// Holds the stock of an Order that is being placed, and starts the workflow that ends its payment window.
/// Whatever fails, the stock comes back: by itself at the latest.
/// </summary>
public sealed class StockHold(
    IStockReservations reservations, ITemporalClient temporal, IOptions<BuyingOptions> options, ILogger<StockHold> logger)
{
    // Cleaning up must finish even when the Buyer has gone, but never hang.
    private static readonly TimeSpan CleanupTimeout = TimeSpan.FromSeconds(10);

    /// <summary>Reserves every Order line or none; what is short comes back.</summary>
    public Task<IReadOnlyList<ReservationShortfall>> ReserveAsync(Order order, CancellationToken ct) =>
        reservations.ReserveAsync(
            order.Id,
            order.Lines.ToDictionary(l => l.ProductId, l => l.Quantity),
            order.ExpiresAt + options.Value.ReservationGrace,
            ct);

    /// <summary>Starts the payment window. When it can't, frees the stock again and returns false.</summary>
    public async Task<bool> TryStartWindowAsync(Order order, CancellationToken ct)
    {
        try
        {
            await temporal.StartWorkflowAsync(
                (OrderWorkflow wf) => wf.RunAsync(order.Id.Value, order.ExpiresAt),
                new WorkflowOptions(OrderWorkflow.WorkflowId(order.Id), OrderWorkflow.TaskQueue)
                {
                    Rpc = new RpcOptions { CancellationToken = ct, Timeout = CleanupTimeout },
                });
            return true;
        }
        catch (Exception e)
        {
            logger.LogError(e, "The payment window of Order {OrderId} couldn't be started", order.Id);
            using var cleanup = new CancellationTokenSource(CleanupTimeout);
            // If this fails too, the Reservations lapse by themselves.
            await reservations.ReleaseAsync(order.Id, cleanup.Token);
            if (e is not RpcException) throw;
            return false;
        }
    }

    /// <summary>The Order wasn't saved: let its workflow release the stock now instead of at the deadline.</summary>
    public async Task EndWindowAsync(OrderId id)
    {
        try
        {
            await temporal.GetWorkflowHandle<OrderWorkflow>(OrderWorkflow.WorkflowId(id))
                .SignalAsync(wf => wf.PaymentWindowElapsedAsync(), new() { Rpc = new RpcOptions { Timeout = CleanupTimeout } });
        }
        catch (RpcException e)
        {
            logger.LogWarning(e, "Order {OrderId} wasn't saved; its stock is released when the payment window lapses", id);
        }
    }
}
