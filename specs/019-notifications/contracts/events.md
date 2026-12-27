# Events

JSON in a CloudEvents envelope, on the Dapr pub/sub component `pubsub`. The topic is the kind. Delivery is at least once and in any
order. `eventId` stays the same however often an event is sent. Every event also has the `accountId` to tell, except
`flash-sale-started`.

| Topic | Published by | Also carries | Notification |
|-------|--------------|--------------|--------------|
| `checkout-payment-due` | Buying | `checkoutId`, `total`, `expiresAt` | Your Checkout expires soon |
| `checkout-paid` | Buying | `checkoutId`, `total`, `paidAt` | Payment received |
| `checkout-expired` | Buying | `checkoutId` | Your Checkout expired |
| `refund-completed` | Buying | `checkoutId`, `refundId`, `amount` | Refund complete |
| `product-removed` | Catalog | `productId`, `productName` | One of your Products was removed |
| `cart-flash-sale-started` | Buying | `flashSaleId`, `endsAt`, `productNames` | Flash Sale in your Cart |
| `flash-sale-started` | Catalog, for Buying | `flashSaleId`, `endsAt`, `offers` | None: Buying finds the Carts and publishes the one above |

Events carry no address, phone number or email address.
