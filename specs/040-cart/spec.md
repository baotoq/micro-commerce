# Cart

What a Buyer wants to buy. C# with ASP.NET Core and EF Core, on PostgreSQL.

## Scenarios

1. A Buyer adds a mug twice and has one line with quantity 2.
2. A Buyer signs in on another device and finds the same Cart.
3. The price of a Product in the Cart changes. The Cart page shows the new price.
4. A Product in the Cart sells out or is unpublished. The line stays, says so, and holds back the Checkout until the Buyer
   removes or changes it.

## Requirements

- **FR-001**: An Account MUST have at most one Cart, with at most 50 lines of 1 to 99 units.
- **FR-002**: A line MUST hold only a Product ID and a quantity. The page MUST combine it with the price from Catalog and what is
  available from Inventory.
- **FR-003**: A Cart MUST NOT hold stock.
- **FR-004**: Checkout MUST be able to read a Cart, and to remove what was bought, with gRPC. Removing the same purchase twice
  MUST remove it once.
- **FR-005**: What a Buyer adds while a purchase is being placed MUST stay in the Cart.
- **FR-006**: An Account MUST reach only its own Cart.
