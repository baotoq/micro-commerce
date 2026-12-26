# HTTP API Contract: Buyer Cart and Checkout Placement

The common rules of [002](../../002-product-catalog/contracts/http-api.md) apply. Every route needs a
signed-in Account (401 otherwise), and the Account always comes from the token.

| Method and route | Request | Success | Errors |
|------------------|---------|---------|--------|
| `GET /cart` | | 200 `CartResponse` | |
| `POST /cart/lines` | `{ variantId, quantity }` | 200 `CartResponse` | 400, 404 not visible to Buyers, 409 `cart-conflict`, 422 a Cart limit |
| `PUT /cart/lines/{variantId}` | `{ quantity }` | 200 `CartResponse` | 400, 404, 409 `cart-conflict` |
| `DELETE /cart/lines/{variantId}` | | 200 `CartResponse` | 404, 409 `cart-conflict` |
| `POST /checkouts` | `{ deliveryAddress, expectedTotal }` | 201 `CheckoutResponse` | 400, 409 (below), 503 `checkout-unavailable` |
| `GET /checkouts?page&pageSize` | | 200 paged `CheckoutResponse` | 400 |
| `GET /checkouts/{id}` | | 200 `CheckoutResponse` | 404 |

`POST /checkouts` conflicts, checked in this order:

| `type` | Meaning |
|--------|---------|
| `checkout-open` | The Account has a Checkout awaiting payment: `checkoutId` names it |
| `cart-empty` | Nothing to buy |
| `cart-lines-not-buyable` | `lines` lists each `{ variantId, reason, availability }` |
| `checkout-total-changed` | The live total differs from `expectedTotal` |
| `cart-conflict` | The Cart changed while placing |

A `reason` is `Unavailable`, `NotEnoughAvailable`, `OwnMerchant` or `TotalTooLarge`. A Cart line has at most
one, null while it can be bought, and `availability` only with `NotEnoughAvailable`.

The Merchant's and Platform Operator's Product responses of 002 gain `reserved` on each Variant.

```jsonc
// CartResponse. total = itemsTotal + shippingTotal, over the lines without a reason
{ "lines": [ { "variantId": "…", "quantity": 2, "productId": "…", "productName": "Mug", "optionValues": ["Red"],
    "shopId": "…", "shopName": "Sunny Mugs", "unitPrice": 120000, "lineTotal": 240000, "coverImageUrl": null,
    "availability": null, "reason": null } ],
  "itemsTotal": 240000, "shippingTotal": 30000, "total": 270000 }

// CheckoutResponse. status is AwaitingPayment or Expired
{ "id": "…", "status": "AwaitingPayment", "placedAt": "…", "expiresAt": "…",
  "deliveryAddress": { "recipientName": "…", "phone": "…", "street": "…", "ward": "…", "province": "Hà Nội" },
  "itemsTotal": 240000, "shippingTotal": 30000, "total": 270000,
  "merchants": [ { "merchantId": "…", "shopName": "Sunny Mugs", "subtotal": 240000, "shippingFee": 30000,
    "lines": [ { "variantId": "…", "productId": "…", "productName": "Mug", "optionValues": ["Red"], "unitPrice": 120000, "quantity": 2 } ] } ] }
```
