using System.Collections.Concurrent;
using MicroCommerce.ApiService.Features.Buying;
using MicroCommerce.Domain.SharedKernel;
using Temporalio.Activities;
using Temporalio.Client;
using Temporalio.Testing;
using Temporalio.Worker;

namespace MicroCommerce.UnitTests.Features.Buying;

/// <summary>Runs the real workflow on Temporal's time-skipping test server, so the payment window passes instantly.</summary>
public class CheckoutWorkflowTests
{
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(15);

    [Fact]
    public async Task Reminds_the_buyer_then_expires_and_releases_when_the_payment_window_ends()
    {
        var (calls, started) = await RunAsync(Window, _ => Task.CompletedTask);

        calls.Select(c => c.Name).ShouldBe(["AnnouncePaymentDue", "ExpireCheckout", "ReleaseReservations", "AnnounceCheckoutExpired"]);
        (calls[0].At - started).ShouldBeInRange(TimeSpan.FromMinutes(10) - TimeSpan.FromSeconds(5), TimeSpan.FromMinutes(11));
        (calls[1].At - started).ShouldBeGreaterThanOrEqualTo(Window - TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task A_payment_window_shorter_than_the_reminder_has_none()
    {
        var (calls, _) = await RunAsync(CheckoutWorkflow.ReminderLead, _ => Task.CompletedTask);

        calls.Select(c => c.Name).ShouldBe(["ExpireCheckout", "ReleaseReservations", "AnnounceCheckoutExpired"]);
    }

    // 019 FR-006: a message broker that is away doesn't keep the stock from the next Buyer.
    [Fact]
    public async Task A_reminder_that_fails_does_not_delay_the_expiry()
    {
        var (calls, started) = await RunAsync(Window, _ => Task.CompletedTask, reminderFails: true);

        var expiry = calls.Single(c => c.Name == "ExpireCheckout");
        (expiry.At - started).ShouldBeInRange(Window - TimeSpan.FromSeconds(5), Window + TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task The_signal_ends_the_wait_early()
    {
        var (calls, started) = await RunAsync(Window, handle => handle.SignalAsync(wf => wf.PaymentWindowElapsedAsync()));

        calls.Select(c => c.Name).ShouldBe(["ExpireCheckout", "ReleaseReservations", "AnnounceCheckoutExpired"]);
        (calls[0].At - started).ShouldBeLessThan(TimeSpan.FromMinutes(5));
    }

    [Fact]
    public async Task A_deadline_already_past_expires_at_once()
    {
        var (calls, started) = await RunAsync(TimeSpan.FromMinutes(-1), _ => Task.CompletedTask);

        calls.Count.ShouldBe(3);
        (calls[0].At - started).ShouldBeLessThan(TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task A_payment_ends_the_wait_and_consumes_the_stock()
    {
        var (calls, started) = await RunAsync(Window, handle => handle.SignalAsync(wf => wf.PaidAsync()));

        calls.Select(c => c.Name).ShouldBe(["ConsumeReservations", "AnnounceCheckoutPaid"]);
        (calls[0].At - started).ShouldBeLessThan(TimeSpan.FromMinutes(5));
    }

    [Fact]
    public async Task A_payment_whose_signal_was_lost_is_found_when_the_window_ends()
    {
        var (calls, _) = await RunAsync(Window, _ => Task.CompletedTask, paid: true);

        calls.Select(c => c.Name).ShouldBe(["AnnouncePaymentDue", "ExpireCheckout", "ConsumeReservations", "AnnounceCheckoutPaid"]);
    }

    private static async Task<(IReadOnlyList<(string Name, DateTime At)> Calls, DateTime Started)> RunAsync(
        TimeSpan window, Func<WorkflowHandle<CheckoutWorkflow>, Task> act, bool paid = false, bool reminderFails = false)
    {
        await using var env = await WorkflowEnvironment.StartTimeSkippingAsync();
        var activities = new RecordingActivities(paid, reminderFails);
        var id = CheckoutId.New();
        var started = await env.GetCurrentTimeAsync();

        using var worker = new TemporalWorker(
            env.Client,
            new TemporalWorkerOptions($"test-{Guid.NewGuid()}").AddAllActivities(activities).AddWorkflow<CheckoutWorkflow>());
        await worker.ExecuteAsync(async () =>
        {
            var handle = await env.Client.StartWorkflowAsync(
                (CheckoutWorkflow wf) => wf.RunAsync(id.Value, new DateTimeOffset(DateTime.SpecifyKind(started, DateTimeKind.Utc)) + window),
                new WorkflowOptions(CheckoutWorkflow.WorkflowId(id), worker.Options.TaskQueue!));
            await act(handle);
            await handle.GetResultAsync();
        }, TestContext.Current.CancellationToken);

        activities.Calls.ShouldAllBe(c => c.Id == id.Value);
        return (activities.Calls.Select(c => (c.Name, c.At)).ToList(), started);
    }

    private sealed class RecordingActivities(bool paid, bool reminderFails)
    {
        private readonly ConcurrentQueue<(string Name, Guid Id, DateTime At)> _calls = new();

        public IReadOnlyList<(string Name, Guid Id, DateTime At)> Calls => [.. _calls];

        [Activity("ExpireCheckout")]
        public async Task<bool> ExpireAsync(Guid id)
        {
            await Record("ExpireCheckout", id);
            return !paid;
        }

        [Activity("ReleaseReservations")]
        public Task ReleaseAsync(Guid id) => Record("ReleaseReservations", id);

        [Activity("ConsumeReservations")]
        public Task ConsumeAsync(Guid id) => Record("ConsumeReservations", id);

        [Activity("AnnouncePaymentDue")]
        public async Task AnnounceDueAsync(Guid id)
        {
            await Record("AnnouncePaymentDue", id);
            if (reminderFails) throw new InvalidOperationException("The message broker is away");
        }

        [Activity("AnnounceCheckoutPaid")]
        public Task AnnouncePaidAsync(Guid id) => Record("AnnounceCheckoutPaid", id);

        [Activity("AnnounceCheckoutExpired")]
        public Task AnnounceExpiredAsync(Guid id) => Record("AnnounceCheckoutExpired", id);

        private Task Record(string name, Guid id)
        {
            _calls.Enqueue((name, id, ActivityExecutionContext.Current.Info.ScheduledTime));
            return Task.CompletedTask;
        }
    }
}
