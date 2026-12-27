using Vogen;

namespace MicroCommerce.Domain.Buying;

/// <summary>Identifies a Voucher.</summary>
[ValueObject<Guid>]
public readonly partial struct VoucherId
{
    public static VoucherId New() => From(Guid.CreateVersion7());
}
