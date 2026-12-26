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

export type DeliveryAddress = { recipientName: string; phone: string; street: string; ward: string; province: string }

export type OrderLine = {
  variantId: string
  productId: string
  productName: string
  optionValues: string[]
  unitPrice: number
  quantity: number
}

export type Checkout = {
  id: string
  status: 'AwaitingPayment' | 'Expired'
  placedAt: string
  expiresAt: string
  deliveryAddress: DeliveryAddress
  itemsTotal: number
  shippingTotal: number
  total: number
  merchants: { merchantId: string; shopName: string; subtotal: number; shippingFee: number; lines: OrderLine[] }[]
}

/** The 34 provinces since the 2025 reorganisation, as the API accepts them (DeliveryAddress.Provinces). */
export const provinces = [
  'An Giang', 'Bắc Ninh', 'Cà Mau', 'Cao Bằng', 'Cần Thơ', 'Đà Nẵng', 'Đắk Lắk', 'Điện Biên',
  'Đồng Nai', 'Đồng Tháp', 'Gia Lai', 'Hà Nội', 'Hà Tĩnh', 'Hải Phòng', 'Hồ Chí Minh', 'Huế',
  'Hưng Yên', 'Khánh Hòa', 'Lai Châu', 'Lạng Sơn', 'Lào Cai', 'Lâm Đồng', 'Nghệ An', 'Ninh Bình',
  'Phú Thọ', 'Quảng Ngãi', 'Quảng Ninh', 'Quảng Trị', 'Sơn La', 'Tây Ninh', 'Thái Nguyên',
  'Thanh Hóa', 'Tuyên Quang', 'Vĩnh Long',
]
