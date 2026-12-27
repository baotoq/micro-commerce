# Tasks: Buyer Cart, Stock Reservations and Checkout Placement

- [x] T001 Domain: `CheckoutId`, Reservation, Cart, Checkout, DeliveryAddress, with unit tests
- [x] T002 [007] Catalog: `reservations` table, `ICatalogLookup`, `IStockReservations`, Availability in every Buyer read
- [x] T003 [007] Merchant Centre: each Variant's reserved quantity
- [x] T004 Buying: `BuyingDbContext`, migration, registration
- [x] T005 [006] Cart endpoints and functional tests
- [x] T006 [008] `CheckoutWorkflow` and activities, with a time-skipping unit test
- [x] T007 [008] Placement and Checkout read endpoints, with functional and race tests
- [x] T008 [006, 008] Web: Cart, Checkout and Checkouts pages, Cart count, return after sign-in, with Vitest tests
- [x] T009 AppHost test: a Checkout expires after an API restart
- [x] T010 Browser journeys, and explicit speed checks for 006 SC-002, 007 SC-004 and 008 SC-002
- [x] T011 README
- [x] T012 [007] Consume a Paid Checkout's Reservations in Catalog; 009 calls it
- [ ] T013 [007] Put a cancelled Order's units back into stock (with 010)
- [ ] T014 [005] Hide Suspended Merchants in `VisibleToBuyers` (with 005)
