namespace MicroCommerce.Domain.SharedKernel;

/// <summary>Base type for aggregates. State changes only through the aggregate's own methods.</summary>
public abstract class AggregateRoot<TId>
{
    public TId Id { get; init; } = default!;
}
