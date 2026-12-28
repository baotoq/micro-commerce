export type ProductStatus = 'Draft' | 'Published'

export type AdminProduct = {
  id: string
  name: string
  description: string | null
  categoryId: string
  status: ProductStatus
  price: number
  stock: number
  /** What unpaid Orders hold of the stock. */
  reserved: number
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
  stock: number
  coverImageId: string | null
  createdAt: string
}

export const conflictMessages: Record<string, string> = {
  'product-version-conflict': 'This Product changed elsewhere. Reload the page and try again.',
  'image-limit-reached': 'A Product can have at most 9 images.',
}
