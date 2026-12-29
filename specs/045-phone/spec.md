# The shop on a phone

The web app installs on a phone or computer and opens like an app (a PWA). It is the same web app for Buyers and the Admin:
there is no second code base and no app store.

## Scenarios

1. A Buyer adds the shop to the home screen. It has its own icon there and opens without the browser's address bar.
2. A Buyer opens the shop in a lift. A page says that the shop can't be reached. Once there is a connection, the page they wanted
   opens by itself.
3. A Buyer holds the phone in one hand and reaches Shop, Orders and Cart with the thumb. An Admin also has Admin there.

## Requirements

- **FR-001**: Browsers that install web apps MUST offer it for this one, with its icon, in the shape the phone uses.
- **FR-002**: When a page can't be opened because the shop can't be reached, the app MUST say so and MUST try again by itself.
- **FR-003**: The service worker MUST NOT keep anything the shop answered: no prices, stock, Carts, Orders or data of an Account.
  It MAY keep the page that FR-002 shows.
- **FR-004**: On a narrow screen the main pages MUST be tabs at the bottom, clear of the phone's own bar.
- **FR-005**: The browser's bars MUST have the colour of the chosen theme.

## Decisions

- **No offline shopping.** A stale price or stock is worse than none, and nothing can be bought without a connection. So the web app's
  own files aren't kept either, and nobody has to be asked to reload for a new version.
- **A service worker by hand**, about 45 lines, instead of Workbox: there is one file to keep.
- **Signing in is as in the browser**: it ends when the app is closed. Keycloak may still know the Account, and then asks for no password.

## Later

Notifications on the phone while the app is closed (Web Push).
