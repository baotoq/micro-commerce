import type { ShopFormValues } from './ShopForm'
import type { DayViews } from './ViewsChart'

export type OptionDto = { name: string; values: string[] }

export type VariantDto = { id: string; optionValues: string[]; price: number; stock: number; reserved: number; weightGrams: number }

export type ImageRef = { id: string; position: number; url: string }

export type MerchantProduct = {
  id: string
  name: string
  description: string | null
  categoryId: string
  status: 'Draft' | 'Published' | 'Removed'
  options: OptionDto[]
  variants: VariantDto[]
  images: ImageRef[]
  createdAt: string
  version: number
}

export type MerchantProductSummary = {
  id: string
  name: string
  categoryId: string
  status: 'Draft' | 'Published' | 'Removed'
  variantCount: number
  minPrice: number
  maxPrice: number
  totalStock: number
  coverImageUrl: string | null
  createdAt: string
}

export type Page<T> = { items: T[]; page: number; pageSize: number; totalCount: number }

export type ShopProfileResponse = ShopFormValues & { merchantId: string; description: string | null; version: number }

export type FlashSale = {
  id: string
  status: 'Scheduled' | 'Running' | 'Ended'
  startsAt: string
  endsAt: string
  limitPerAccount: number | null
  offers: { variantId: string; productId: string | null; productName: string | null; optionValues: string[]; price: number; units: number; sold: number }[]
}

/** What a Merchant decides about a Voucher: either an amount, or a percentage with an optional limit. */
export type VoucherTerms = {
  code: string
  discountAmount: number | null
  discountPercent: number | null
  discountLimit: number | null
  minimumSpend: number | null
  startsAt: string
  endsAt: string
  totalUses: number
  usesPerAccount: number
}

export type Voucher = VoucherTerms & { id: string; status: 'Scheduled' | 'Running' | 'Ended'; used: number; version: number }

export type Traffic = {
  from: string
  to: string
  totalViews: number
  previousTotalViews: number
  viewsByDay: DayViews[]
  topProducts: { productId: string; name: string; views: number }[]
  topKeywords: { keyword: string; searches: number; viewsOfYourProducts: number }[]
}

export const conflictMessages: Record<string, string> = {
  'product-version-conflict': 'This Product changed elsewhere. Reload the page and try again.',
  'product-removed': 'A Platform Operator removed this Product, so it can no longer be changed.',
  'flash-sale-price': 'The price must stay above the Flash Sale price until the Flash Sale ends.',
  'voucher-code-taken': 'Another of your Vouchers has that code. Choose another one.',
  'voucher-version-conflict': 'This Voucher changed elsewhere. Reload the page and try again.',
  'image-limit-reached': 'A Product can have at most 9 images.',
}
