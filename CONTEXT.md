# MicroCommerce

A multi-merchant marketplace in the style of Shopee: many Merchants sell through one shared catalog, and Buyers shop across all of them in a single place.

## Language

### Parties

**Marketplace**:
The single shared storefront and catalog through which every Merchant sells and every Buyer shops.
_Avoid_: Platform (when meaning the storefront), mall, store

**Account**:
The identity a person signs in with. Every Account can act as a Buyer; an Account may also own one Merchant.
_Avoid_: User, login, profile

**Merchant**:
A selling business on the Marketplace, owned by exactly one Account. Products belong to the Merchant, not to the owning Account. A Merchant has a Pickup Address its parcels ship from.
_Avoid_: Seller, vendor, tenant

**Shop**:
A Merchant's public page on the Marketplace. Each Merchant has exactly one Shop; it is a view of the Merchant, not a separate thing.
_Avoid_: Store, storefront

**Pickup Address**:
Where a Merchant's parcels ship from: street, district and province.
_Avoid_: Warehouse address, origin

**Buyer**:
The role an Account plays when purchasing on the Marketplace. An Account cannot buy from its own Merchant.
_Avoid_: Customer, shopper, user

**Platform Operator**:
Staff running the Marketplace who maintain the Categories and can remove listings. Merchants do not need their approval to start selling.
_Avoid_: Admin, moderator

**Merchant Centre**:
The area of the Marketplace where a Merchant manages its Shop and Products.
_Avoid_: Seller Centre, dashboard, back office

### Catalog

**Product**:
A listing a Merchant offers, holding its name, description, images and Category. A Product is never bought directly; its Variants are.
_Avoid_: Item, listing (as a separate concept)

**Product status**:
_Draft_ → _Published_; a Platform Operator can mark any Product _Removed_. Buyers only see Published Products.

**Variant**:
One purchasable combination of a Product's Option values (e.g. Red / M), with its own price, stock and weight. A Product without Options has a single default Variant.
_Avoid_: SKU, model. A Variant is one combination of Option values, not an Option.

**Option**:
A named way a Product varies (e.g. Colour), with a list of Option values. A Product has at most two.
_Avoid_: Attribute, variation

**Option value**:
One allowed value of an Option (e.g. Red). A Variant picks one value per Option.

**Product image**:
A picture of a Product at a position in its ordered images; the first is the cover. Images belong to the Product, not to a Variant.
_Avoid_: Photo, thumbnail (as a separate concept)

**Availability**:
How many units of a Variant a Buyer can buy right now: its stock less what active Reservations hold. Buyers see Availability, never stock; Merchants see stock.
_Avoid_: Available stock, inventory

**Category**:
A node in the Marketplace-wide category tree maintained by Platform Operators. Every Product sits in exactly one leaf Category.
_Avoid_: Tag, collection, department

### Buying

**Cart**:
An Account's working list of Variants it may buy, across any number of Merchants; one per Account, kept until a Checkout is placed. A Cart holds no stock and no price.
_Avoid_: Basket, wishlist, bag

**Cart line**:
One Variant in a Cart with the quantity wanted. It is read live: if the Variant is no longer buyable (its Product is unpublished or removed, or stock is short), the line stays in the Cart but cannot be checked out until the Buyer fixes it.
_Avoid_: Cart item, entry

**Checkout**:
A Buyer's single act of purchasing a Cart that may span several Merchants, to one Delivery Address. Placing it is all-or-nothing: if any Cart line cannot be bought, no Checkout is placed. A placed Checkout empties the Cart and freezes the Order lines; one Checkout produces one Payment and, once Paid, one Order per Merchant.
_Avoid_: Cart order, master order, transaction

**Order line**:
One Variant bought in a Checkout, with the name, options and unit price it had when the Checkout was placed. A Checkout holds its Order lines grouped by Merchant; once Paid, each Merchant's group becomes that Merchant's Order.
_Avoid_: Line item, checkout line

**Order**:
The part of a paid Checkout belonging to exactly one Merchant, with its own Shipping Fee. An Order exists only after its Checkout is Paid; an Expired Checkout never has Orders.
_Avoid_: Sub-order, purchase, shipment

**Payment**:
The money a Buyer pays for one Checkout, collected once across all of its Orders.
_Avoid_: Charge, transaction

**Payment provider**:
The outside company that collects a Payment from the Buyer and pays Refunds. Only its confirmation makes a Checkout Paid, and card and bank details stay with it. In development it is simulated.
_Avoid_: Gateway, processor, bank

**Payment Attempt**:
One try at collecting a Checkout's Payment: _In progress_, _Succeeded_, _Failed_ or _Abandoned_ (the Buyer started another, or the payment window closed). A Buyer may retry until the payment window closes; at most one attempt succeeds.
_Avoid_: Retry, transaction

**Reservation**:
Stock of a Variant held for a placed Checkout. It is consumed when the Checkout is Paid, which is when the units leave stock, and released if the Checkout expires. A Cart never holds stock.
_Avoid_: Hold, lock, allocation

**Delivery Address**:
Where a Checkout's Orders are delivered; chosen once per Checkout and shared by all its Orders.
_Avoid_: Shipping address

**Shipping Fee**:
What the Buyer pays for delivering one Order: one flat amount per Merchant in a Checkout.
_Avoid_: Delivery fee, postage

### Lifecycle

**Payment window**:
How long a placed Checkout may stay Awaiting Payment before it Expires.

**Checkout status**:
_Awaiting Payment_ → _Paid_, or _Expired_ if no Payment Attempt succeeds within the payment window.

### Notifications

**Notification**:
One message to one Account about something that happened to what it buys or sells, shown under the bell until it is 90 days old. Important ones are also emailed.
_Avoid_: Alert, message, inbox item

**Email preference**:
Whether an Account wants emails about one kind of Notification. Emails about money can't be turned off.
_Avoid_: Subscription, opt-in

### Money

All amounts are in one Marketplace currency, and listed prices are final (tax is not modelled).

**Refund**:
Money returned to a Buyer in full because it can't count as the Payment: it arrived after the Checkout Expired, came on top of a Payment, or wasn't the exact total. An Expired Checkout is never revived.
_Avoid_: Chargeback, reversal
