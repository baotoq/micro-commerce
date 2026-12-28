# Inventory

How many units there are, and who they are held for. C# with ASP.NET Core and EF Core, on PostgreSQL.

It is apart from Cart because the two share nothing: a Cart is a wish, and a Reservation is a promise.

## Scenarios

1. One mug is left and two Buyers place an Order at the same moment. One gets it, the other is told that it is sold out.
2. A Buyer places an Order and doesn't pay. After 15 minutes the units can be bought again.
3. A Buyer pays. The held units leave stock.
4. An Order asks for two Products and one is short. Neither is held.
5. An Admin counts the shelf and sets the stock to 3 while 5 units are held. Nothing can be bought until it is above 5 again.

## Requirements

- **FR-001**: Availability MUST be stock less what Reservations hold, and never below 0. Buyers MUST see Availability, never stock.
- **FR-002**: Reserving MUST hold every line of an Order or none, and name each line that is short.
- **FR-003**: No unit MUST ever be promised twice, whatever happens at the same moment.
- **FR-004**: Reserving, releasing and consuming MUST be repeatable per Order without a further effect.
- **FR-005**: A Reservation MUST end by itself if nobody ends it: 5 minutes after the payment window, or a day after it once
  Checkout's saga has taken over. A payment made in time still consumes it.
- **FR-006**: A released Reservation MUST NOT be consumed, and a consumed one MUST NOT be released.
- **FR-007**: Only an Admin MAY change stock, and only against the version they read, so a sale in between isn't undone. Checkout reserves, releases and consumes with gRPC.
- **FR-008**: 200 Buyers racing for 10 units MUST end with exactly 10 sold.
- **FR-009**: Anyone MUST be able to read the Availability of up to 100 Products in one request. A Product that nobody counted
  yet, or that Inventory never heard of, has none: Inventory doesn't ask Catalog whether it exists. Cart
  asks the same with gRPC.
