using FastEndpoints;
using FluentValidation;
using MicroCommerce.ApiService.Features.Accounts;
using MicroCommerce.ApiService.Features.Buying.Data;
using MicroCommerce.ApiService.Features.Catalog;
using MicroCommerce.ApiService.Infrastructure;
using MicroCommerce.Domain.Buying;
using MicroCommerce.Domain.SharedKernel;
using Microsoft.EntityFrameworkCore;
using Temporalio.Api.Enums.V1;
using Temporalio.Client;
using Temporalio.Exceptions;
using Order = MicroCommerce.Domain.Buying.Order;

namespace MicroCommerce.ApiService.Features.Buying;

/// <param name="Status">Only Orders with this status; every Order without it.</param>
public sealed record ListAdminOrdersRequest(OrderStatus? Status, int? Page, int? PageSize);

public sealed class ListAdminOrdersValidator : Validator<ListAdminOrdersRequest>
{
    public ListAdminOrdersValidator()
    {
        RuleFor(x => x.Status).IsInEnum().WithMessage("status must be an Order status.");
        RuleFor(x => x.Page).GreaterThanOrEqualTo(1).WithMessage("page must be 1 or more.");
        RuleFor(x => x.PageSize).GreaterThanOrEqualTo(1).WithMessage("pageSize must be 1 or more.");
    }
}

/// <summary>Every Buyer's Orders, for Admins (042 FR-007).</summary>
public sealed class ListAdminOrdersEndpoint(BuyingDbContext db) : Endpoint<ListAdminOrdersRequest, PagedResponse<OrderResponse>>
{
    public override void Configure()
    {
        Get("/orders");
        Group<AdminGroup>();
        Summary(s =>
        {
            s.Summary = "Every Order, newest first";
            s.Responses[400] = "Not a status, or page or pageSize below 1.";
        });
    }

    public override async Task HandleAsync(ListAdminOrdersRequest req, CancellationToken ct)
    {
        var (page, pageSize) = Paging.Normalize(req.Page, req.PageSize);
        var orders = db.Orders.AsNoTracking();
        if (req.Status is { } status) orders = orders.Where(o => o.Status == status);
        var total = await orders.CountAsync(ct);
        var items = await orders
            .OrderByDescending(o => o.PlacedAt).ThenByDescending(o => o.Id)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .ToListAsync(ct);

        await Send.OkAsync(new PagedResponse<OrderResponse>(items.Select(OrderResponse.From).ToList(), page, pageSize, total), ct);
    }
}

/// <summary>An Admin marks a Paid Order as Delivered. Its workflow saves that and tells the Buyer, so neither gets lost.</summary>
public sealed class DeliverOrderEndpoint(BuyingDbContext db, ITemporalClient temporal, ILogger<DeliverOrderEndpoint> logger)
    : Endpoint<GetOrderRequest, OrderResponse>
{
    // Saving is quick. Only the announcement can take longer, and nobody has to wait for that.
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    public override void Configure()
    {
        Post("/orders/{id}/deliver");
        Group<AdminGroup>();
        Summary(s =>
        {
            s.Summary = "Mark a Paid Order as Delivered";
            s.Responses[200] = "It is Delivered, now or before.";
            s.Responses[404] = "No such Order.";
            s.Responses[409] = "order-not-paid: only a Paid Order can be marked as Delivered.";
            s.Responses[503] = "order-unavailable: it couldn't be saved now. Try again.";
        });
    }

    public override async Task HandleAsync(GetOrderRequest req, CancellationToken ct)
    {
        var id = OrderId.From(req.Id);
        var order = await FindAsync(id, ct);
        if (order is null)
        {
            await Send.NotFoundAsync(ct);
            return;
        }

        if (order.Status == OrderStatus.Paid)
        {
            await DeliverAsync(id, ct);
            order = await FindAsync(id, ct);
        }

        await Send.ResultAsync(order!.Status switch
        {
            OrderStatus.Delivered => TypedResults.Ok(OrderResponse.From(order)),
            OrderStatus.Paid => Problems.OrderUnavailableResult(),
            _ => Problems.Conflict(Problems.OrderNotPaid),
        });
    }

    private Task<Order?> FindAsync(OrderId id, CancellationToken ct) => db.Orders.AsNoTracking().SingleOrDefaultAsync(o => o.Id == id, ct);

    private async Task DeliverAsync(OrderId id, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(Timeout);
        try
        {
            await temporal.ExecuteWorkflowAsync(
                (DeliverOrderWorkflow wf) => wf.RunAsync(id.Value),
                new WorkflowOptions(DeliverOrderWorkflow.WorkflowId(id), OrderWorkflow.TaskQueue)
                {
                    // Two Admins at once share one.
                    IdConflictPolicy = WorkflowIdConflictPolicy.UseExisting,
                    Rpc = new RpcOptions { CancellationToken = timeout.Token },
                });
        }
        catch (Exception e) when (e is RpcException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            logger.LogWarning(e, "Marking Order {OrderId} as Delivered takes longer, or couldn't be started", id);
        }
    }
}
