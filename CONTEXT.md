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
A selling business on the Marketplace, owned by exactly one Account. Products, Orders and money belong to the Merchant, not to the owning Account. A Merchant has a Pickup Address its parcels ship from.
_Avoid_: Seller, vendor, tenant

**Suspended Merchant**:
A Merchant a Platform Operator has barred from selling: its Products are hidden and cannot be included in a newly placed Checkout, but anything already placed (a Checkout awaiting Payment, in-flight Orders) carries on normally.
_Avoid_: Banned, disabled, deactivated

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
Staff running the Marketplace who can suspend Merchants and remove listings. Merchants do not need their approval to start selling.
_Avoid_: Admin, moderator

**Merchant Centre**:
The area of the Marketplace where a Merchant manages its Shop, Products, Orders and Merchant Balance.
_Avoid_: Seller Centre, dashboard, back office

### Catalog

**Product**:
A listing a Merchant offers, holding its name, description, images and Category. A Product is never bought directly; its Variants are.
_Avoid_: Item, listing (as a separate concept)

**Product status**:
_Draft_ → _Published_; a Platform Operator can mark any Product _Removed_. Buyers only see Published Products of Merchants that are not suspended.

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

**Flash Sale**:
A lower price for some of one Merchant's Variants, for a set time and number of units. While it runs and has units left, it is the Variant's price; otherwise the normal price applies. Units count as sold from placement, stay sold once Paid, and come back when the Checkout expires. The Merchant bears the cost.
_Avoid_: Deal, promotion, campaign

**Voucher**:
A Merchant's code that takes an amount or a percentage off the Order lines a Checkout buys from that Merchant, never off the Shipping Fee. A Checkout takes at most one per Merchant. A use counts from placement and comes back when the Checkout expires. It applies after a Flash Sale, and the Merchant bears the cost.
_Avoid_: Coupon, promo code, discount code

**Category**:
A node in the Marketplace-wide category tree maintained by Platform Operators. Every Product sits in exactly one leaf Category.
_Avoid_: Tag, collection, department

### Traffic

**Product view**:
One opening of a Published Product's page. It keeps the Search keyword that led to it, if any, and never says who opened it. A Merchant opening its own Product isn't a Product view.
_Avoid_: Hit, impression, visit

**Search keyword**:
What was searched for in the Marketplace, ignoring letter case and extra spaces but keeping diacritics. Merchants only see keywords searched at least 3 times in a period.
_Avoid_: Search term, query (when meaning the counted keyword)

**Traffic Overview**:
The page of the Merchant Centre that shows a Merchant's Product views by day, its most viewed Products and the Marketplace's popular Search keywords.
_Avoid_: Dashboard, analytics

### Buying

**Cart**:
An Account's working list of Variants it may buy, across any number of Merchants; one per Account, kept until a Checkout is placed. A Cart holds no stock and no price.
_Avoid_: Basket, wishlist, bag

**Cart line**:
One Variant in a Cart with the quantity wanted. It is read live: if the Variant is no longer buyable (its Product is unpublished or removed, its Merchant is suspended, or stock is short), the line stays in the Cart but cannot be checked out until the Buyer fixes it.
_Avoid_: Cart item, entry

**Checkout**:
A Buyer's single act of purchasing a Cart that may span several Merchants, to one Delivery Address. Placing it is all-or-nothing: if any Cart line cannot be bought, no Checkout is placed. A placed Checkout empties the Cart and freezes the Order lines; one Checkout produces one Payment and, once Paid, one Order per Merchant.
_Avoid_: Cart order, master order, transaction

**Order line**:
One Variant bought in a Checkout, with the name, options and unit price it had when the Checkout was placed. A Checkout holds its Order lines grouped by Merchant; once Paid, each Merchant's group becomes that Merchant's Order.
_Avoid_: Line item, checkout line

**Order**:
The part of a paid Checkout belonging to exactly one Merchant, shipped, tracked and cancelled independently of the other Orders. An Order exists only after its Checkout is Paid; an Expired Checkout never has Orders.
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
Stock of a Variant held for a placed Checkout. It is consumed when the Checkout is Paid, which is when the units leave stock, and released if the Checkout expires. An Order cancelled before shipping puts its units back into stock. A Cart never holds stock.
_Avoid_: Hold, lock, allocation

**Return Request**:
A Buyer's claim for a full Refund of a Delivered Order while its money is still in Escrow. It always covers the whole Order. The Merchant can accept or refuse it; silence past the Merchant response deadline counts as acceptance, and a refusal goes to a Platform Operator to decide.
_Avoid_: Dispute, claim, RMA

**Delivery Address**:
Where a Checkout's Orders are delivered; chosen once per Checkout and shared by all its Orders.
_Avoid_: Shipping address

### Lifecycle

**Payment window**:
How long a placed Checkout may stay Awaiting Payment before it Expires.

**Ship-by deadline**:
How long a Merchant has to ship an Order before it is cancelled automatically.

**Confirmation period**:
How long after Delivered an Order stays in Escrow, open to a Return Request, before it Completes on its own. It stops while a Return Request is open.

**Merchant response deadline**:
How long a Merchant has to answer a Return Request before it is accepted automatically.

**Checkout status**:
_Awaiting Payment_ → _Paid_, or _Expired_ if no Payment Attempt succeeds within the payment window.

**Order status**:
Starts at _To Ship_, when its Checkout is Paid. _To Ship_ → _Shipped_ → _Delivered_ → _Completed_; also _Cancelled_ (before shipping) and _Return Requested_ → _Refunded_ or back to the Delivered path if the request is rejected. An Order still To Ship can be cancelled by the Buyer or the Merchant, and is cancelled automatically when the ship-by deadline passes. An Order becomes Completed when the Buyer confirms receipt or the confirmation period lapses, and that is when its money leaves Escrow. While Return Requested, the Order stays in Escrow and does not Complete. Cancelled and Refunded Orders are paid back from Escrow, never from a Merchant Balance.

### Notifications

**Notification**:
One message to one Account about something that happened to what it buys or sells, shown under the bell until it is 90 days old. Important ones are also emailed.
_Avoid_: Alert, message, inbox item

**Email preference**:
Whether an Account wants emails about one kind of Notification. Emails about money can't be turned off.
_Avoid_: Subscription, opt-in

### Shipping

**Carrier**:
The logistics provider that quotes Shipping Fees from parcel weight and origin/destination provinces, and reports an Order's progress from Shipped to Delivered. One Order is one parcel.
_Avoid_: Courier, logistics partner

**Shipping Fee**:
The Carrier's price for delivering one Order, charged to the Buyer per Order and passed through the Marketplace to the Carrier. It never reaches a Merchant Balance, Commission is not taken from it, and it is refunded in full if the Order is cancelled before shipping.
_Avoid_: Delivery fee, postage

### Money

All amounts are in one Marketplace currency, and listed prices are final (tax is not modelled).

**Escrow**:
Money from a Payment that the Marketplace holds for an Order until the Buyer confirms receipt or the confirmation period lapses.
_Avoid_: Hold, pending funds

**Commission**:
The Marketplace's cut, a flat rate across the Marketplace, deducted from an Order's amount (excluding its Shipping Fee) when it leaves Escrow.
_Avoid_: Fee, take rate

**Merchant Balance**:
Money released from Escrow (minus Commission) that a Merchant has earned but not yet withdrawn.
_Avoid_: Wallet, earnings, account balance

**Refund**:
Money returned to a Buyer: for a Cancelled Order or accepted Return Request (taken from Escrow), or for money that can't count as the Payment because it arrived after the Checkout Expired, came on top of a Payment, or wasn't the exact total (returned in full; an Expired Checkout is never revived).
_Avoid_: Chargeback, reversal

**Payout**:
A Merchant's withdrawal of money from its Merchant Balance.
_Avoid_: Withdrawal, settlement, disbursement
