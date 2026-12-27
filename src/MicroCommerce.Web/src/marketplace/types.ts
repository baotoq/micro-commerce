export type ShopSummary = { id: string; shopName: string }

export type ProductCard = {
  id: string
  name: string
  categoryId: string
  minPrice: number
  maxPrice: number
  available: boolean
  onFlashSale: boolean
  coverImageUrl: string | null
  shop: ShopSummary
}

/** A Variant as Buyers see it now. With a Flash Sale, `price` is the lower one. */
export type MarketplaceVariant = {
  id: string
  optionValues: string[]
  price: number
  availability: number
  flashSale: { normalPrice: number; remaining: number; endsAt: string } | null
}

export type ProductDetail = {
  id: string
  name: string
  description: string | null
  category: { id: string; name: string }
  options: { name: string; values: string[] }[]
  variants: MarketplaceVariant[]
  images: { id: string; url: string }[]
  shop: ShopSummary
  serverTime: string
}

export type Page<T> = { items: T[]; page: number; pageSize: number; totalCount: number }
