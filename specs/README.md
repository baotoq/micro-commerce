# Specs

The shop is seven small services. [037](037-shop/spec.md) is the whole picture; 038 to 044 are one service each, and
045 is the web app on a phone.

| Spec | Service | Language | Today |
|------|---------|----------|-------|
| [037](037-shop/spec.md) | The shop: contexts, contracts, the purchase, order of work | | |
| [038](038-catalog/spec.md) | Catalog | Python | `src/catalog` |
| [039](039-media/spec.md) | Media | Rust | `src/media` |
| [040](040-cart/spec.md) | Cart | C# | `src/cart` |
| [041](041-inventory/spec.md) | Inventory | C# | `src/inventory` |
| [042](042-checkout/spec.md) | Checkout | Go | `src/checkout` |
| [043](043-payment/spec.md) | Payment | TypeScript | `src/payment` |
| [044](044-notifications/spec.md) | Notifications | Go | `src/notifications` |
| [045](045-phone/spec.md) | The web app on a phone | TypeScript | `src/web` |

These specs use the words of the finished shop, such as Order and Admin. [CONTEXT.md](../CONTEXT.md) describes the code as it
is now, and changes together with the code.

Specs 001 to 036 were removed when the shop was simplified. Comments in the code still name them, such as `009 FR-003`. They
are in the Git history: `git show 251fdce:specs/009-checkout-payment/spec.md`.
