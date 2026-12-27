export type CartLineReason = 'Unavailable' | 'NotEnoughAvailable' | 'FlashSaleLimit' | 'OwnMerchant' | 'TotalTooLarge'

export type CartLine = {
  variantId: string
  quantity: number
  productId: string | null
  productName: string | null
  optionValues: string[]
  shopId: string | null
  shopName: string | null
  unitPrice: number | null
  lineTotal: number | null
  coverImageUrl: string | null
  /** Only when the line asks for more than is available. */
  availability: number | null
  reason: CartLineReason | null
}

export type Cart = { lines: CartLine[]; itemsTotal: number; shippingTotal: number; total: number }

export type VoucherChoice = { merchantId: string; code: string }

/** Why a Voucher can't be used. */
export type VoucherRefusal = 'Unknown' | 'NotStarted' | 'Ended' | 'UsedUp' | 'AlreadyUsed' | 'BelowMinimum'

/** What the Cart would cost with some Vouchers. The minimum is there only when it isn't reached. */
export type CheckoutPreview = {
  itemsTotal: number
  discountTotal: number
  shippingTotal: number
  total: number
  vouchers: { merchantId: string; code: string; discount: number; reason: VoucherRefusal | null; minimumSpend: number | null }[]
}

export type DeliveryAddress = { recipientName: string; phone: string; street: string; ward: string; province: string }

export type OrderLine = {
  variantId: string
  productId: string
  productName: string
  optionValues: string[]
  unitPrice: number
  quantity: number
}

export type RefundCause = 'CheckoutExpired' | 'AlreadyPaid' | 'WrongAmount'

export type Checkout = {
  id: string
  status: 'AwaitingPayment' | 'Paid' | 'Expired'
  placedAt: string
  expiresAt: string
  paidAt: string | null
  deliveryAddress: DeliveryAddress
  itemsTotal: number
  discountTotal: number
  shippingTotal: number
  total: number
  merchants: {
    merchantId: string
    shopName: string
    subtotal: number
    voucherCode: string | null
    discount: number
    shippingFee: number
    lines: OrderLine[]
  }[]
  /** Oldest first. */
  attempts: { id: string; status: 'InProgress' | 'Succeeded' | 'Failed' | 'Abandoned'; startedAt: string }[]
  refunds: { id: string; amount: number; cause: RefundCause; requestedAt: string; completedAt: string | null }[]
}

/** The 34 provinces since the 2025 reorganisation, as the API accepts them (DeliveryAddress.Provinces). */
export const provinces = [
  'An Giang', 'Bắc Ninh', 'Cà Mau', 'Cao Bằng', 'Cần Thơ', 'Đà Nẵng', 'Đắk Lắk', 'Điện Biên',
  'Đồng Nai', 'Đồng Tháp', 'Gia Lai', 'Hà Nội', 'Hà Tĩnh', 'Hải Phòng', 'Hồ Chí Minh', 'Huế',
  'Hưng Yên', 'Khánh Hòa', 'Lai Châu', 'Lạng Sơn', 'Lào Cai', 'Lâm Đồng', 'Nghệ An', 'Ninh Bình',
  'Phú Thọ', 'Quảng Ngãi', 'Quảng Ninh', 'Quảng Trị', 'Sơn La', 'Tây Ninh', 'Thái Nguyên',
  'Thanh Hóa', 'Tuyên Quang', 'Vĩnh Long',
]
