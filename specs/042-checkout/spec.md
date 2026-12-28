# Checkout

Turns a Cart into an Order and sees it through. Go with Kratos v3 and Temporal, on PostgreSQL. The steps are in
[037](../037-shop/spec.md#the-purchase).

## Scenarios

1. A Buyer gives a Delivery Address, places the Order for the total shown, pays, and sees it as Paid.
2. A price changed after the page was opened. The Buyer sees the new total and decides again.
3. The Buyer closes the browser. After 15 minutes the Order is Cancelled and the stock is free.
4. The service crashes after the stock was held. When it is back, the Order goes on or is cancelled; no stock stays held.
5. The payment arrives after the Order was cancelled. The Order stays Cancelled and the Buyer gets the money back.
6. An Admin marks a Paid Order as Delivered, and the Buyer is told.

## Requirements

- **FR-001**: An Order MUST go Awaiting Payment → Paid → Delivered, or Awaiting Payment → Cancelled. Nothing else.
- **FR-002**: An Order MUST keep the names, prices, Shipping Fee and Delivery Address of the moment it was placed.
- **FR-003**: Placing MUST be all or nothing, and MUST be refused when the total isn't the one the Buyer confirmed.
- **FR-004**: An Account MUST have at most one Order that is Awaiting Payment.
- **FR-005**: The payment window MUST be 15 minutes, and MUST go on across restarts.
  An Order can be placed while Payment is away. When the window closes, Checkout closes the payment and cancels only if the
  Order wasn't paid. If Payment stays away for a minute, it cancels anyway, and money that still arrives goes back.
- **FR-006**: The Shipping Fee MUST be one fixed amount per Order, from the configuration. The Cart shows the same amount.
- **FR-007**: A Buyer MUST see only their own Orders. An Admin sees all, and MAY mark a Paid one as Delivered.
- **FR-008**: It MUST publish `order-payment-due`, `order-paid`, `order-cancelled` and `order-delivered`. The events carry no
  address.
- **FR-009**: It MUST ask Payment for a Refund when money arrives for an Order that can't be paid any more.
- **FR-010**: The Cart MUST lose only what the Order bought, once. When Cart is away at that moment, the saga does it later.
- **FR-011**: What Temporal keeps about an Order MUST NOT hold the Delivery Address or any contact details.
- **FR-012**: When a service comes back after an outage, however long, Checkout MUST reach it again within seconds, and MUST
  repeat a step that waited for it within 10 seconds.
