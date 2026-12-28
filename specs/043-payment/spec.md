# Payment

Takes the money for an Order and gives it back when it must. TypeScript with Fastify, on PostgreSQL.

No real money moves: the payment provider is simulated, on a page where one approves or declines. It confirms later and over
HTTP, as a real one would, and can be told to confirm late or several times.

## Scenarios

1. A Buyer approves a payment. Checkout hears of it once, however often the provider confirms it.
2. A Buyer declines, tries again, and approves. The Order is paid once.
3. The service stops right after it stored a confirmation. When it is back, Checkout still hears of it.
4. The payment window closes while a confirmation is on its way. Either the Order is Paid, or the money goes back; never both.
5. A Buyer pays twice in two tabs. The second payment is refunded.
6. Someone sends a made-up confirmation. It is refused.

## Requirements

- **FR-001**: A payment MUST have an Order ID, an amount and a deadline, and any number of Payment Attempts, of which at most one
  succeeds.
- **FR-002**: A confirmation MUST be signed by the provider, and MUST be checked before it is read.
- **FR-003**: `payment-succeeded` and `refund-completed` MUST be stored in the same transaction as the change (transactional
  outbox), and sent until the message broker takes them.
- **FR-004**: Money with the wrong amount, after the deadline, or on top of a payment MUST be refunded in full, once.
- **FR-005**: Checkout MUST be able to open a payment, to close it and to ask for a Refund with gRPC. Asking twice has one
  effect. Closing answers whether the Order was paid, and nothing counts as paying it afterwards.
- **FR-006**: Card or bank details MUST NOT reach this service.
- **FR-007**: The simulated provider MUST exist only where it is switched on, and that is never in production.
- **FR-008**: An Admin MUST be able to see the Refunds. A Buyer sees the Payment Attempts and Refunds of their own Orders.
- **FR-009**: gRPC MUST refuse a caller that doesn't show the services' shared token.
