# Specs

The shop is being rebuilt as small services. [037](037-shop/spec.md) is the whole picture; each other spec is one service.

| Spec | Service | Language | Today |
|------|---------|----------|-------|
| [037](037-shop/spec.md) | The shop: contexts, contracts, the purchase, order of work | | |
| [038](038-catalog/spec.md) | Catalog | Python | Inside `MicroCommerce.ApiService` |
| [039](039-media/spec.md) | Media | Rust | Inside `MicroCommerce.ApiService`, without resizing |
| [040](040-cart/spec.md) | Cart | C# | Inside `MicroCommerce.ApiService` |
| [041](041-inventory/spec.md) | Inventory | C# | Inside `MicroCommerce.ApiService` |
| [042](042-checkout/spec.md) | Checkout | Go | Inside `MicroCommerce.ApiService`, in C# |
| [043](043-payment/spec.md) | Payment | TypeScript | Inside `MicroCommerce.ApiService`, in C# |
| [044](044-notifications/spec.md) | Notifications | Go | `MicroCommerce.Notifications` |

These specs use the words of the finished shop, such as Order and Admin. [CONTEXT.md](../CONTEXT.md) describes the code as it
is now, and changes together with the code.

Specs 001 to 036 were removed when the shop was simplified. Comments in the code still name them, such as `009 FR-003`. They
are in the Git history: `git show 251fdce:specs/009-checkout-payment/spec.md`.
