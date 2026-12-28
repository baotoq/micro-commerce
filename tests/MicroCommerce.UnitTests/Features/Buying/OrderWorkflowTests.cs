using System.Collections.Concurrent;
using MicroCommerce.ApiService.Features.Buying;
using MicroCommerce.Domain.SharedKernel;
using Temporalio.Activities;
using Temporalio.Client;
using Temporalio.Testing;
using Temporalio.Worker;

namespace MicroCommerce.UnitTests.Features.Buying;

/// <summary>Runs the real workflow on Temporal's time-skipping test server, so the payment window passes instantly.</summary>
public class OrderWorkflowTests
{
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(15);

    [Fact]
    public async Task Reminds_the_buyer_then_cancels_and_releases_when_the_payment_window_ends()
    {
        var (calls, started) = await RunAsync(Window, (_, _) => Task.CompletedTask);

        calls.Select(c => c.Name).ShouldBe(["OpenPayment", "AnnouncePaymentDue", "ClosePayment", "CancelOrder", "ReleaseReservations", "AnnounceOrderCancelled"]);
        (calls[1].At - started).ShouldBeInRange(TimeSpan.FromMinutes(10) - TimeSpan.FromSeconds(5), TimeSpan.FromMinutes(11));
        (calls[2].At - started).ShouldBeGreaterThanOrEqualTo(Window - TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task A_payment_window_shorter_than_the_reminder_has_none()
    {
        var (calls, _) = await RunAsync(OrderWorkflow.ReminderLead, (_, _) => Task.CompletedTask);

        calls.Select(c => c.Name).ShouldBe(["OpenPayment", "ClosePayment", "CancelOrder", "ReleaseReservations", "AnnounceOrderCancelled"]);
    }

    // 019 FR-006: a message broker that is away doesn't keep the stock from the next Buyer.
    [Fact]
    public async Task A_reminder_that_fails_does_not_delay_the_cancellation()
    {
        var (calls, started) = await RunAsync(Window, (_, _) => Task.CompletedTask, reminderFails: true);

        var cancellation = calls.Single(c => c.Name == "CancelOrder");
        (cancellation.At - started).ShouldBeInRange(Window - TimeSpan.FromSeconds(5), Window + TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task The_signal_ends_the_wait_early()
    {
        var (calls, started) = await RunAsync(Window, async (handle, opened) =>
        {
            await opened;
            await handle.SignalAsync(wf => wf.PaymentWindowElapsedAsync());
        });

        calls.Select(c => c.Name).ShouldBe(["OpenPayment", "ClosePayment", "CancelOrder", "ReleaseReservations", "AnnounceOrderCancelled"]);
        (calls[1].At - started).ShouldBeLessThan(TimeSpan.FromMinutes(5));
    }

    // Opened after it was closed, a Cancelled Order could be paid.
    [Fact]
    public async Task An_opening_that_is_under_way_finishes_before_the_payment_closes()
    {
        var (calls, _) = await RunAsync(Window, async (handle, _) =>
        {
            await Task.Delay(TimeSpan.FromMilliseconds(200));
            await handle.SignalAsync(wf => wf.PaymentWindowElapsedAsync());
        }, openingTakes: TimeSpan.FromSeconds(1));

        calls.Select(c => c.Name).ShouldBe(["OpenPayment", "ClosePayment", "CancelOrder", "ReleaseReservations", "AnnounceOrderCancelled"]);
    }

    [Fact]
    public async Task A_deadline_already_past_cancels_at_once()
    {
        var (calls, started) = await RunAsync(TimeSpan.FromMinutes(-1), (_, _) => Task.CompletedTask);

        calls.Select(c => c.Name).ShouldBe(["ClosePayment", "CancelOrder", "ReleaseReservations", "AnnounceOrderCancelled"]);
        (calls[0].At - started).ShouldBeLessThan(TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task A_payment_ends_the_wait_and_consumes_the_stock()
    {
        var (calls, started) = await RunAsync(Window, async (handle, opened) =>
        {
            await opened;
            await handle.SignalAsync(wf => wf.PaidAsync());
        });

        calls.Select(c => c.Name).ShouldBe(["OpenPayment", "ConsumeReservations", "AnnounceOrderPaid"]);
        (calls[1].At - started).ShouldBeLessThan(TimeSpan.FromMinutes(5));
    }

    [Fact]
    public async Task A_payment_whose_signal_was_lost_is_found_when_the_window_ends()
    {
        var (calls, _) = await RunAsync(Window, (_, _) => Task.CompletedTask, paid: true);

        calls.Select(c => c.Name).ShouldBe(["OpenPayment", "AnnouncePaymentDue", "ClosePayment", "CancelOrder", "ConsumeReservations", "AnnounceOrderPaid"]);
    }

    // The stock comes back even if Payment stays away: soon after the window, not hours later.
    [Fact]
    public async Task A_payment_service_that_is_away_does_not_keep_the_stock()
    {
        var (calls, started) = await RunAsync(Window, (_, _) => Task.CompletedTask, paymentAway: true);

        calls.Count(c => c.Name == "OpenPayment").ShouldBeGreaterThan(10);
        calls.Count(c => c.Name == "ClosePayment").ShouldBeGreaterThan(1);
        var cancellation = calls.Single(c => c.Name == "CancelOrder");
        (cancellation.At - started).ShouldBeInRange(Window, Window + OrderWorkflow.CloseLimit + TimeSpan.FromMinutes(1));
    }

    private static async Task<(IReadOnlyList<(string Name, DateTime At)> Calls, DateTime Started)> RunAsync(
        TimeSpan window, Func<WorkflowHandle<OrderWorkflow>, Task, Task> act, bool paid = false, bool reminderFails = false, bool paymentAway = false,
        TimeSpan openingTakes = default)
    {
        await using var env = await WorkflowEnvironment.StartTimeSkippingAsync();
        var activities = new RecordingActivities(paid, reminderFails, paymentAway, openingTakes);
        var id = OrderId.New();
        var started = await env.GetCurrentTimeAsync();

        using var worker = new TemporalWorker(
            env.Client,
            new TemporalWorkerOptions($"test-{Guid.NewGuid()}").AddAllActivities(activities).AddWorkflow<OrderWorkflow>());
        await worker.ExecuteAsync(async () =>
        {
            var handle = await env.Client.StartWorkflowAsync(
                (OrderWorkflow wf) => wf.RunAsync(new PlacedOrder(id.Value, Guid.NewGuid(), 1_000, new DateTimeOffset(DateTime.SpecifyKind(started, DateTimeKind.Utc)) + window)),
                new WorkflowOptions(OrderWorkflow.WorkflowId(id), worker.Options.TaskQueue!));
            await act(handle, activities.Opened);
            await handle.GetResultAsync();
        }, TestContext.Current.CancellationToken);

        activities.Recorded().ShouldAllBe(c => c.Id == id.Value);
        return (activities.Recorded().Select(c => (c.Name, c.At)).ToList(), started);
    }

    private sealed class RecordingActivities(bool paid, bool reminderFails, bool paymentAway, TimeSpan openingTakes)
    {
        private readonly TaskCompletionSource _opened = new(TaskCreationOptions.RunContinuationsAsynchronously);

        private readonly ConcurrentQueue<(string Name, Guid Id, DateTime At)> _calls = new();

        public IReadOnlyList<(string Name, Guid Id, DateTime At)> Recorded() => [.. _calls];

        public Task Opened => _opened.Task;

        [Activity("OpenPayment")]
        public async Task OpenAsync(PlacedOrder order)
        {
            await Task.Delay(openingTakes);
            await ReachPayment("OpenPayment", order.OrderId);
            _opened.TrySetResult();
        }

        [Activity("ClosePayment")]
        public Task CloseAsync(Guid id) => ReachPayment("ClosePayment", id);

        [Activity("CancelOrder")]
        public async Task<bool> CancelAsync(Guid id)
        {
            await Record("CancelOrder", id);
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

        [Activity("AnnounceOrderPaid")]
        public Task AnnouncePaidAsync(Guid id) => Record("AnnounceOrderPaid", id);

        [Activity("AnnounceOrderCancelled")]
        public Task AnnounceCancelledAsync(Guid id) => Record("AnnounceOrderCancelled", id);

        private async Task ReachPayment(string name, Guid id)
        {
            await Record(name, id);
            if (paymentAway) throw new InvalidOperationException("Payment is away");
        }

        private Task Record(string name, Guid id)
        {
            _calls.Enqueue((name, id, ActivityExecutionContext.Current.Info.ScheduledTime));
            return Task.CompletedTask;
        }
    }
}
