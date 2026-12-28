using MicroCommerce.Carts.Domain;
using Vogen;

namespace MicroCommerce.Carts.Data;

/// <summary>
/// The EF Core converters for the domain's typed values, so that the domain itself knows nothing of EF Core. Add one
/// <c>[EfCoreConverter&lt;T&gt;]</c> per type that is stored.
/// </summary>
[EfCoreConverter<AccountId>]
[EfCoreConverter<OrderId>]
[EfCoreConverter<ProductId>]
internal sealed partial class VogenEfCoreConverters;
