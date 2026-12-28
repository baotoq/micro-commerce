export type ProductCard = {
  id: string
  name: string
  categoryId: string
  price: number
  coverImageId: string | null
}

export type ProductDetail = {
  id: string
  name: string
  description: string | null
  category: { id: string; name: string }
  price: number
  /** The first is the cover. */
  imageIds: string[]
}

/** How many of a Product can be bought now. */
export type Availability = { productId: string; availability: number }

export type Page<T> = { items: T[]; page: number; pageSize: number; totalCount: number }
