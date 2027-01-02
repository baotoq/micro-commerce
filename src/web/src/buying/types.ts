export type CartLineReason = 'Unavailable' | 'NotEnoughAvailable' | 'TotalTooLarge'

export type CartLine = {
  productId: string
  quantity: number
  productName: string | null
  unitPrice: number | null
  lineTotal: number | null
  coverImageId: string | null
  /** Only when the line asks for more than is available. */
  availability: number | null
  reason: CartLineReason | null
}

export type Cart = { lines: CartLine[]; itemsTotal: number; shippingFee: number; total: number }

export type DeliveryAddress = { recipientName: string; phone: string; street: string; ward: string; province: string }

export type OrderLine = {
  productId: string
  productName: string
  unitPrice: number
  quantity: number
}

export type RefundCause = 'TooLate' | 'OrderCancelled' | 'AlreadyPaid' | 'WrongAmount'

export const orderStatuses = ['AwaitingPayment', 'Paid', 'Delivered', 'Cancelled'] as const

export type OrderStatus = (typeof orderStatuses)[number]

export const statusText: Record<OrderStatus, string> = {
  AwaitingPayment: 'Awaiting Payment',
  Paid: 'Paid',
  Delivered: 'Delivered',
  Cancelled: 'Cancelled',
}

export type Order = {
  id: string
  status: OrderStatus
  placedAt: string
  expiresAt: string
  paidAt: string | null
  deliveredAt: string | null
  deliveryAddress: DeliveryAddress
  itemsTotal: number
  shippingFee: number
  total: number
  lines: OrderLine[]
}

/** How an Order's payment goes, as Payment tells it. */
export type Payment = {
  paidAt: string | null
  /** Oldest first. */
  attempts: { id: string; status: 'InProgress' | 'Succeeded' | 'Failed' | 'Abandoned'; startedAt: string }[]
  refunds: { id: string; amount: number; cause: RefundCause; requestedAt: string; completedAt: string | null }[]
}

/** The 34 provinces since the 2025 reorganisation, as the API accepts them (DeliveryAddress.Provinces). */
export const provinces = [
  'An Giang',
  'Bắc Ninh',
  'Cà Mau',
  'Cao Bằng',
  'Cần Thơ',
  'Đà Nẵng',
  'Đắk Lắk',
  'Điện Biên',
  'Đồng Nai',
  'Đồng Tháp',
  'Gia Lai',
  'Hà Nội',
  'Hà Tĩnh',
  'Hải Phòng',
  'Hồ Chí Minh',
  'Huế',
  'Hưng Yên',
  'Khánh Hòa',
  'Lai Châu',
  'Lạng Sơn',
  'Lào Cai',
  'Lâm Đồng',
  'Nghệ An',
  'Ninh Bình',
  'Phú Thọ',
  'Quảng Ngãi',
  'Quảng Ninh',
  'Quảng Trị',
  'Sơn La',
  'Tây Ninh',
  'Thái Nguyên',
  'Thanh Hóa',
  'Tuyên Quang',
  'Vĩnh Long',
]
