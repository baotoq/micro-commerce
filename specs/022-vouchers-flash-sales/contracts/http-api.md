# HTTP API Contract: Flash Sales

The common rules of [002](../../002-product-catalog/contracts/http-api.md) apply.

| Method and route | Who | Success | Errors |
|------------------|-----|---------|--------|
| `POST /merchant/flash-sales` | Merchant | 201 `FlashSaleResponse` | 400, 401, 403, 409 `flash-sale-overlap`, 422 a price that isn't lower, or an end in the past |
| `GET /merchant/flash-sales?page&pageSize` | Merchant | 200 paged `FlashSaleResponse`, the latest to start first | 400, 401, 403 |
| `GET /marketplace/products/{id}/live` | Everyone | 200 `text/event-stream` | 404 |

```jsonc
// POST. startsAt may be in the past: it then starts at once. At most 7 days
{ "startsAt": "…", "endsAt": "…", "limitPerAccount": 2, "offers": [ { "variantId": "…", "price": 60000, "units": 10 } ] }

// FlashSaleResponse. status is Scheduled, Running or Ended
{ "id": "…", "status": "Running", "startsAt": "…", "endsAt": "…", "limitPerAccount": 2,
  "offers": [ { "variantId": "…", "productId": "…", "productName": "Mug", "optionValues": [], "price": 60000, "units": 10, "sold": 3 } ] }

// The live stream sends an "offers" event at once, on every change, and at least every 15 seconds
event: offers
data: { "serverTime": "…", "variants": [ { "id": "…", "optionValues": [], "price": 60000, "availability": 50,
        "flashSale": { "normalPrice": 100000, "remaining": 7, "endsAt": "…" } } ] }
```

Changes to existing responses:

- A Variant of `GET /marketplace/products/{id}` gains `flashSale`, null at the normal price. `price` is always
  the price now. The Product gains `serverTime`.
- A Product card gains `onFlashSale`, and its price range uses the prices now.
- A Cart line's `reason` can be `FlashSaleLimit`; `availability` is then how many this Account can still buy.
- `PUT /merchant/products/{id}` can answer 409 `flash-sale-price`.
