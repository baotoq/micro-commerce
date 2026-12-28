export type ProductStatus = 'Draft' | 'Published'

export type AdminProduct = {
  id: string
  name: string
  description: string | null
  categoryId: string
  status: ProductStatus
  price: number
  /** The first is the cover. */
  imageIds: string[]
  createdAt: string
  version: number
}

export type AdminProductSummary = {
  id: string
  name: string
  categoryId: string
  status: ProductStatus
  price: number
  coverImageId: string | null
  createdAt: string
}

export type Stock = {
  productId: string
  stock: number
  /** What unpaid Orders hold of the stock. */
  reserved: number
  /** 0 when nobody counted it yet. */
  version: number
}

export const conflictMessages: Record<string, string> = {
  'product-version-conflict': 'This Product changed elsewhere. Reload the page and try again.',
  'stock-version-conflict': 'The stock changed, by a sale for example. Reload the page and try again.',
  'image-limit-reached': 'A Product can have at most 9 images.',
}
