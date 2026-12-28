export type ImageRef = { id: string; position: number; url: string }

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
  images: ImageRef[]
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
  coverImageUrl: string | null
  createdAt: string
}

export const conflictMessages: Record<string, string> = {
  'product-version-conflict': 'This Product changed elsewhere. Reload the page and try again.',
  'image-limit-reached': 'A Product can have at most 9 images.',
}
