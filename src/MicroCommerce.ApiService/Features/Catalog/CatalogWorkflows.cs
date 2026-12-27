using System.Linq.Expressions;
using Temporalio.Client;
using Temporalio.Exceptions;

namespace MicroCommerce.ApiService.Features.Catalog;

/// <summary>Starts the Catalog's workflows, which only announce what was already saved.</summary>
public sealed class CatalogWorkflows(ITemporalClient temporal, ILogger<CatalogWorkflows> logger)
{
    public const string TaskQueue = "catalog";

    /// <summary>Never fails what the caller did: when Temporal is away, only the announcement is missing (019 FR-006).</summary>
    public async Task TryStartAsync<TWorkflow>(Expression<Func<TWorkflow, Task>> run, string id)
    {
        try
        {
            await temporal.StartWorkflowAsync(run, new WorkflowOptions(id, TaskQueue)
            {
                // Not the request's token: the change is saved, so a client that hangs up must not stop this.
                Rpc = new RpcOptions { Timeout = TimeSpan.FromSeconds(5) },
            });
        }
        catch (WorkflowAlreadyStartedException)
        {
            // The same change was announced before.
        }
        catch (RpcException e)
        {
            logger.LogError(e, "Workflow {WorkflowId} couldn't be started, so nobody is told", id);
        }
    }
}
