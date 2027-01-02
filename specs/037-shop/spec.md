# The shop

One shop with one kind of Admin, split into seven services. It follows Google's
[Online Boutique](https://github.com/GoogleCloudPlatform/microservices-demo), a bit simpler: currency conversion, ads and
the load generator are left out, and shipping is a fixed fee. It adds what that demo doesn't show: a
database per service, stock that is held while the Buyer pays, and a purchase that survives a crash.

## What people can do

- **Visitor**: browse and search Products by Category.
- **Buyer** (signed in): fill a Cart, place an Order, pay, and follow the Order. They are told about it under the bell and by
  email.
- **Admin**: manage Categories, Products, images and stock, see Orders and Refunds, and mark a Paid Order as Delivered.

## Services

| Service | Owns | Must not know |
|---------|------|---------------|
| Catalog | Products, Categories, the current price, search, recommendations | Stock, Orders |
| Media | Image files and their sizes | Which Product an image belongs to |
| Cart | What a Buyer wants to buy: Product IDs and quantities | Prices, stock |
| Inventory | Stock and Reservations | Names, prices |
| Checkout | Orders, their status, and the price and name at the time of purchase | How a payment is taken |
| Payment | Payment Attempts, Refunds, the simulated payment provider | What is in an Order |
| Notifications | Notifications and Email preferences | Everything else; it only listens |

Keycloak does the sign-in.

## Rules between services

- **SR-001**: Each service has its own database and its own login to it. No service reads another's data.
- **SR-002**: A service calls another only when it needs the answer now, with gRPC. Everything else is an event.
- **SR-003**: The web app talks HTTP and JSON to one address, which routes to the services. gRPC isn't reachable from outside.
- **SR-004**: Every service checks the access token of a person's request itself.
- **SR-005**: An event is stored in the same transaction as the change it announces, or is sent by a durable workflow. It can
  arrive twice or out of order, and its consumer handles that. It travels as a [CloudEvent](https://cloudevents.io): `id` is its
  event ID, so the same event always has the same one, and `type` is `microcommerce.<service>.v1.<topic>`.
- **SR-006**: Every service reports its health and sends traces, so one click is one trace across all of them. Placing
  an Order and paying for it are two clicks, and the Order's trace links to that of its payment.
- **SR-007**: Contracts (protobuf files and event schemas) live in the service that owns them. A change keeps old readers working.

## The purchase

Checkout runs it as a saga on Temporal. Each step can be repeated without harm.

| Step | Calls | When it fails |
|------|-------|---------------|
| 1. Read the Cart and the current prices | Cart, Catalog | No Order. A changed total is shown to the Buyer first |
| 2. Hold the stock, all or nothing | Inventory | No Order; the Buyer sees which Product is short |
| 3. Save the Order as Awaiting Payment and empty the Cart | Cart | Release the stock |
| 4. Open the payment, wait up to 15 minutes for it, then close it | Payment | Cancel the Order and release the stock |
| 5. Payment succeeded: from here on, only forward | | |
| 6. Take the held units out of stock, mark the Order Paid | Inventory | Repeat until it works |
| 7. Tell the Buyer | Notifications, by event | Repeat; the Order is not affected |

- **SR-008**: A payment that is late, wrong or doubled is refunded in full. A Cancelled Order never becomes Paid.
- **SR-009**: If Catalog or Cart is down, no new Order can be placed, but placed Orders can still be paid.
- **SR-010**: If Notifications is down, buying still works and the emails arrive later.

## The web app

- **SR-011**: Signing in leads back to the page that it started from, such as an Order that an email links to. When Keycloak
  has ended the session meanwhile, the page says so and asks to sign in again.
- **SR-012**: The home page's address holds the search, the Category and the page. Back returns to the same Products, and a link
  shows them to others.

## Order of work

After each step a Buyer can still buy. A new service is written from scratch, and the code it replaces is then deleted.

1. Remove what doesn't belong in a simple shop: Flash Sales, Vouchers, the Traffic Overview with ClickHouse, the sample process.
2. One shop, one Admin: no Merchants, one price and one stock per Product, one Order per purchase.
3. Media. It is the smallest, so it shows how a service in a new language is built, tested and traced here.
4. Payment. From here on the purchase crosses services.
5. Catalog.
6. Checkout.
7. What is left of the first, single .NET service becomes Cart and Inventory. All seven services exist now.

The local data is sample data: it is created again, not converted. The Kubernetes manifests follow later.

## Not in this shop

Several sellers, Flash Sales, Vouchers, Options and Variants, returns, carriers, reviews, wishlists, chat, saved addresses, and
sales or traffic reports.
