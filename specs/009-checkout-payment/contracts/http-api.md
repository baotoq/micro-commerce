# HTTP API Contract: Checkout Payment

The common rules of [002](../../002-product-catalog/contracts/http-api.md) apply.

| Method and route | Who | Request | Success | Errors |
|------------------|-----|---------|---------|--------|
| `POST /checkouts/{id}/payment-attempts` | The Checkout's Buyer | | 201 `{ attemptId, redirectUrl }` | 401, 404, 409 `checkout-paid` or `checkout-expired`, 503 `payment-unavailable` |
| `POST /payments/confirmations` | The payment provider, by signature | `{ attemptId, result, amount }` | 204, also when repeated | 400, 401, 404, 503 `payment-unavailable` (send it again) |
| `GET /ops/refunds?page&pageSize` | Platform Operator | | 200 paged Refunds, newest first | 400, 401, 403 |

The browser goes to `redirectUrl`. A `result` is `Approved` or `Declined`, and `amount` is what the provider
received. The header `Payment-Signature` holds the hex HMAC-SHA256 of the exact body.

`CheckoutResponse` (008) gains:

```jsonc
{ "status": "Paid",             // AwaitingPayment, Paid or Expired
  "paidAt": "…",                // null unless Paid
  "attempts": [ { "id": "…", "status": "Succeeded", "startedAt": "…" } ],   // InProgress, Succeeded, Failed, Abandoned
  "refunds": [ { "id": "…", "amount": 270000, "cause": "AlreadyPaid",      // CheckoutExpired, AlreadyPaid, WrongAmount
      "requestedAt": "…", "completedAt": null } ] }
```

## Simulated provider

Only while `SimulatedProvider:Enabled` is on, and public, like a real provider's page.

| Method and route | Request | Success | Errors |
|------------------|---------|---------|--------|
| `GET /simulated-provider/payments/{id}` | | 200 `{ attemptId, amount, returnPath, status }` | 404 |
| `POST /simulated-provider/payments/{id}/decision` | `{ approve, delaySeconds, times }` | 204 | 400, 404, 409 `simulated-payment-decided` |

`delaySeconds` is 0 to 3600 and `times`, how often the confirmation is sent, is 1 to 10. A payment nobody
decides closes after an hour, which is longer than the payment window, so that a Buyer can pay too late.
