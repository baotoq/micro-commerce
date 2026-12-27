using System.Collections.Concurrent;
using MicroCommerce.ApiService.Features.Buying.Payments;
using MicroCommerce.ApiService.Features.SimulatedProvider;
using Temporalio.Activities;
using Temporalio.Client;
using Temporalio.Exceptions;
using Temporalio.Testing;
using Temporalio.Worker;

namespace MicroCommerce.UnitTests.Features.SimulatedProvider;

/// <summary>The simulated provider confirms as told: when, how often and with which result (009 FR-013).</summary>
public class SimulatedPaymentWorkflowTests
{
    private static readonly SimulatedPayment Payment = new(Guid.NewGuid(), 150_000, "/checkouts/1");

    [Fact]
    public async Task Confirms_late_and_repeatedly_when_told_to()
    {
        var (sent, status, started) = await RunAsync(async handle =>
        {
            (await handle.QueryAsync(wf => wf.State)).Status.ShouldBe(SimulatedPaymentStatus.Open);
            await handle.ExecuteUpdateAsync(wf => wf.DecideAsync(new SimulatedDecision(true, DelaySeconds: 1200, Times: 3)));
        });

        sent.Select(s => s.Confirmation).ShouldBe(Enumerable.Repeat(new PaymentConfirmation(Payment.AttemptId, PaymentResult.Approved, 150_000), 3));
        (sent[0].At - started).ShouldBeGreaterThanOrEqualTo(TimeSpan.FromSeconds(1195));
        status.ShouldBe(SimulatedPaymentStatus.Approved);
    }

    [Fact]
    public async Task Only_the_first_decision_counts()
    {
        var (sent, status, _) = await RunAsync(async handle =>
        {
            await handle.ExecuteUpdateAsync(wf => wf.DecideAsync(new SimulatedDecision(false, 60, 1)));
            await Should.ThrowAsync<WorkflowUpdateFailedException>(() =>
                handle.ExecuteUpdateAsync(wf => wf.DecideAsync(new SimulatedDecision(true, 0, 1))));
        });

        sent.ShouldHaveSingleItem().Confirmation.Result.ShouldBe(PaymentResult.Declined);
        status.ShouldBe(SimulatedPaymentStatus.Declined);
    }

    [Fact]
    public async Task Closes_without_a_word_when_nobody_decides()
    {
        var (sent, status, _) = await RunAsync(_ => Task.CompletedTask);

        sent.ShouldBeEmpty();
        status.ShouldBe(SimulatedPaymentStatus.Closed);
    }

    private static async Task<(IReadOnlyList<(PaymentConfirmation Confirmation, DateTime At)> Sent, SimulatedPaymentStatus Status, DateTime Started)> RunAsync(
        Func<WorkflowHandle<SimulatedPaymentWorkflow>, Task> act)
    {
        await using var env = await WorkflowEnvironment.StartTimeSkippingAsync();
        var activities = new RecordingActivities();
        var started = await env.GetCurrentTimeAsync();
        var status = SimulatedPaymentStatus.Open;

        using var worker = new TemporalWorker(
            env.Client,
            new TemporalWorkerOptions($"test-{Guid.NewGuid()}").AddAllActivities(activities).AddWorkflow<SimulatedPaymentWorkflow>());
        await worker.ExecuteAsync(async () =>
        {
            var handle = await env.Client.StartWorkflowAsync(
                (SimulatedPaymentWorkflow wf) => wf.RunAsync(Payment),
                new WorkflowOptions($"payment-{Guid.NewGuid()}", worker.Options.TaskQueue!));
            await act(handle);
            await handle.GetResultAsync();
            status = (await handle.QueryAsync(wf => wf.State)).Status;
        }, TestContext.Current.CancellationToken);

        return ([.. activities.Sent], status, started);
    }

    private sealed class RecordingActivities
    {
        public ConcurrentQueue<(PaymentConfirmation Confirmation, DateTime At)> Sent { get; } = new();

        [Activity("SendConfirmation")]
        public Task SendAsync(PaymentConfirmation confirmation)
        {
            Sent.Enqueue((confirmation, ActivityExecutionContext.Current.Info.ScheduledTime));
            return Task.CompletedTask;
        }
    }
}
