# HTTP API Contract: Vouchers and Flash Sales

The common rules of [002](../../002-product-catalog/contracts/http-api.md) apply.

## Flash Sales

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

## Vouchers

| Method and route | Who | Success | Errors |
|------------------|-----|---------|--------|
| `POST /merchant/vouchers` | Merchant | 201 `VoucherResponse` | 400, 401, 403, 409 `voucher-code-taken`, 422 already over |
| `GET /merchant/vouchers?page&pageSize` | Merchant | 200 paged `VoucherResponse`, newest first | 400, 401, 403 |
| `PUT /merchant/vouchers/{id}` | Merchant | 200 `VoucherResponse` | as `POST`, 404, 409 `voucher-version-conflict`, 422 a change that a used Voucher can't take |
| `POST /merchant/vouchers/{id}/end` | Merchant | 200 `VoucherResponse`, also when repeated | 401, 403, 404 |
| `POST /checkouts/preview` | Buyer | 200 `CheckoutPreviewResponse` | 400, 401 |

```jsonc
// POST and PUT. Either discountAmount, or discountPercent (1 to 90) with an optional discountLimit. PUT adds "version"
{ "code": "TET2027", "discountPercent": 10, "discountLimit": 50000, "minimumSpend": 200000,
  "startsAt": "…", "endsAt": "…", "totalUses": 100, "usesPerAccount": 1 }

// VoucherResponse adds these. status is Scheduled, Running or Ended
{ "id": "…", "status": "Running", "used": 3, "version": 1 }

// POST /checkouts/preview: what the Cart would cost. At most one Voucher per Merchant
{ "vouchers": [ { "merchantId": "…", "code": "TET2027" } ] }

// CheckoutPreviewResponse. reason is null, Unknown, NotStarted, Ended, UsedUp, AlreadyUsed or BelowMinimum;
// minimumSpend is there only with BelowMinimum
{ "itemsTotal": 300000, "discountTotal": 30000, "shippingTotal": 30000, "total": 300000,
  "vouchers": [ { "merchantId": "…", "code": "TET2027", "discount": 30000, "reason": null, "minimumSpend": null } ] }
```

Changes to existing operations:

- `POST /checkouts` takes an optional `vouchers`, as in the preview, and `expectedTotal` is after the discount. It can
  answer 409 `vouchers-not-usable`, whose `vouchers` lists the refused ones with their reasons.
- `CheckoutResponse` gains `discountTotal`, and each Merchant in it `voucherCode` (or null) and `discount`.
