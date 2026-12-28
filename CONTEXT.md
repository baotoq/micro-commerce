# MicroCommerce

A simple online shop: one shop, run by its Admins, where Buyers find Products, pay for them and get them delivered.

## Language

### Parties

**Account**:
The identity a person signs in with. Every Account can act as a Buyer; some are also Admins.
_Avoid_: User, login, profile

**Buyer**:
The role an Account plays when it purchases.
_Avoid_: Customer, shopper, user

**Admin**:
An Account that runs the shop: Categories, Products, images and stock, Orders and Refunds.
_Avoid_: Operator, moderator, staff, seller

### Catalog

**Product**:
Something the shop sells, with a name, a description, images, a Category and one price. How many there are of it is its Stock.
_Avoid_: Item, listing, SKU

**Product status**:
_Draft_ ⇄ _Published_. Buyers only see Published Products.

**Product image**:
A picture of a Product at a position in its ordered images; the first is the cover. The Product knows its ID, and Media has the file.
_Avoid_: Photo, thumbnail (as a separate concept)

**Category**:
A node in the shop's category tree, maintained by Admins. Every Product sits in exactly one leaf Category.
_Avoid_: Tag, collection, department

**Recommendation**:
Another Published Product of the same Category, shown under a Product that a visitor looks at.
_Avoid_: Related item, upsell

### Inventory

**Stock**:
How many units of a Product are on hand, as an Admin counted them, less those that were sold. A Product that nobody counted has none.
_Avoid_: Quantity, inventory (for the number)

**Availability**:
How many units of a Product a Buyer can buy right now: its stock less what active Reservations hold. Buyers see Availability, never stock; Admins see stock.
_Avoid_: Available stock, inventory

**Reservation**:
Stock of a Product held for a placed Order. It is consumed when the Order is Paid, which is when the units leave stock, and released if the Order is Cancelled. A Cart never holds stock.
_Avoid_: Hold, lock, allocation

### Buying

**Cart**:
An Account's working list of Products it may buy; one per Account, kept until an Order is placed. A Cart holds no stock and no price.
_Avoid_: Basket, wishlist, bag

**Cart line**:
One Product in a Cart with the quantity wanted. It is read live: if the Product can no longer be bought (it is unpublished, or stock is short), the line stays in the Cart but holds back the purchase until the Buyer fixes it.
_Avoid_: Cart item, entry

**Checkout**:
The step in which a Buyer gives the Delivery Address and places an Order. It is a page, and the service that owns Orders, never a thing that is stored.
_Avoid_: using it for the Order

**Order**:
What a Buyer bought in one go, to one Delivery Address, for one total. Placing it is all-or-nothing: if any Cart line cannot be bought, no Order is placed. A placed Order takes what it bought out of the Cart and freezes its Order lines.
_Avoid_: Purchase (as a thing), transaction, shipment

**Order line**:
One Product in an Order, with the name and unit price it had when the Order was placed.
_Avoid_: Line item

**Payment**:
The money a Buyer pays for one Order, collected once.
_Avoid_: Charge, transaction

**Payment provider**:
The outside company that collects a Payment from the Buyer and pays Refunds. Only its confirmation counts as paying, and card and bank details stay with it. In development it is simulated.
_Avoid_: Gateway, processor, bank

**Payment Attempt**:
One try at collecting an Order's Payment: _In progress_, _Succeeded_, _Failed_ or _Abandoned_ (the Buyer started another, or the payment window closed). A Buyer may retry until the payment window closes; at most one attempt succeeds.
_Avoid_: Retry, transaction

**Delivery Address**:
Where an Order is delivered; chosen when it is placed.
_Avoid_: Shipping address

**Shipping Fee**:
What the Buyer pays for delivering one Order: one flat amount.
_Avoid_: Delivery fee, postage

### Lifecycle

**Payment window**:
How long a placed Order may stay Awaiting Payment before it is Cancelled. When it closes, Payment decides for good whether the money came in time.

**Order status**:
_Awaiting Payment_ → _Paid_ → _Delivered_, or _Cancelled_ if no Payment Attempt succeeds within the payment window. An Admin marks a Paid Order as Delivered. A Cancelled Order is never revived.

### Notifications

**Notification**:
One message to one Account about something that happened to its Orders, shown under the bell until it is 90 days old. Important ones are also emailed.
_Avoid_: Alert, message, inbox item

**Email preference**:
Whether an Account wants emails about one kind of Notification. Emails about money can't be turned off.
_Avoid_: Subscription, opt-in

### Money

All amounts are in one currency, and shown prices are final (tax is not modelled).

**Refund**:
Money returned to a Buyer in full because it can't count as the Payment: it arrived after the payment window closed, came on top of a Payment, or wasn't the exact total, or because the Order was Cancelled although it was paid.
_Avoid_: Chargeback, reversal
