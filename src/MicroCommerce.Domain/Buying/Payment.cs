using MicroCommerce.Domain.Catalog;
using MicroCommerce.Domain.SharedKernel;
using Vogen;

namespace MicroCommerce.Domain.Buying;

/// <summary>Identifies a Payment Attempt, here and at the payment provider.</summary>
[ValueObject<Guid>]
public readonly partial struct PaymentAttemptId
{
    public static PaymentAttemptId New() => From(Guid.CreateVersion7());
}

/// <summary>Identifies a Refund. The payment provider gets it too, so that a repeated request pays once.</summary>
[ValueObject<Guid>]
public readonly partial struct RefundId
{
    public static RefundId New() => From(Guid.CreateVersion7());
}

/// <summary>
/// One try at collecting a Order's Payment. It keeps what the provider says it received, whether or not
/// that counted, so every amount can be traced (043).
/// </summary>
public sealed class PaymentAttempt
{
    internal PaymentAttempt(PaymentAttemptId id, DateTimeOffset startedAt)
    {
        Id = id;
        StartedAt = startedAt;
        Status = PaymentAttemptStatus.InProgress;
    }

    public PaymentAttemptId Id { get; private init; }

    public DateTimeOffset StartedAt { get; private init; }

    public PaymentAttemptStatus Status { get; internal set; }

    /// <summary>What the provider confirmed. Null until it does; set once, which is what makes a repeat harmless.</summary>
    public Money? ReceivedAmount { get; internal set; }

    public DateTimeOffset? ReceivedAt { get; internal set; }
}

/// <summary>In progress → Succeeded, Failed or Abandoned. Only the provider's confirmation makes it Succeeded.</summary>
public enum PaymentAttemptStatus
{
    InProgress,
    Succeeded,
    Failed,
    Abandoned,
}

/// <summary>Money a Payment Attempt brought in that the shop can't keep, returned in full.</summary>
public sealed class Refund
{
    internal Refund(RefundId id, PaymentAttemptId attemptId, Money amount, RefundCause cause, DateTimeOffset requestedAt)
    {
        Id = id;
        AttemptId = attemptId;
        Amount = amount;
        Cause = cause;
        RequestedAt = requestedAt;
    }

    public RefundId Id { get; private init; }

    public PaymentAttemptId AttemptId { get; private init; }

    public Money Amount { get; private init; }

    public RefundCause Cause { get; private init; }

    public DateTimeOffset RequestedAt { get; private init; }

    /// <summary>When the provider accepted it; null until then.</summary>
    public DateTimeOffset? CompletedAt { get; internal set; }
}

public enum RefundCause
{
    /// <summary>The money arrived after the payment window, when the Order was Cancelled.</summary>
    OrderCancelled,

    /// <summary>Another Payment Attempt had already paid the Order.</summary>
    AlreadyPaid,

    /// <summary>The provider received another amount than the Order's total.</summary>
    WrongAmount,
}
