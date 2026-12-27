# HTTP API: Traffic Overview

| Operation | Access | Success | Refusals |
|---|---|---|---|
| `POST /api/marketplace/products/{id}/views` | Public | 204 | 400 invalid `searchQuery`; 404 not a Published Product |
| `POST /api/marketplace/searches` | Public | 204 | 400 blank or over-long `query` |
| `GET /api/merchant/traffic?days=7\|30\|90` | Merchant owner | 200 | 400 other `days`; 401; 403 `merchant-required`; 503 `traffic-unavailable` |

## Record a Product view

```json
{ "searchQuery": "Cốc gốm" }
```

`searchQuery` is optional: the search whose results the Product was opened from. 204 is also the answer
when the Account owns the Product's Merchant, and then nothing is counted.

## Record a search

```json
{ "query": "Cốc gốm" }
```

## Traffic Overview

`days` defaults to 30. Days are in Vietnam time and `to` is today.

```json
{
  "from": "2026-11-27",
  "to": "2026-12-26",
  "totalViews": 42,
  "previousTotalViews": 30,
  "viewsByDay": [{ "date": "2026-11-27", "views": 0 }],
  "topProducts": [{ "productId": "…", "name": "Stoneware mug", "views": 12 }],
  "topKeywords": [{ "keyword": "cốc gốm", "searches": 9, "viewsOfYourProducts": 4 }]
}
```
