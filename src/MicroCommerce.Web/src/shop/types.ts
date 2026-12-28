export type ProductCard = {
  id: string
  name: string
  categoryId: string
  price: number
  available: boolean
  coverImageId: string | null
}

export type ProductDetail = {
  id: string
  name: string
  description: string | null
  category: { id: string; name: string }
  price: number
  /** How many can be bought now. */
  availability: number
  /** The first is the cover. */
  imageIds: string[]
}

export type Page<T> = { items: T[]; page: number; pageSize: number; totalCount: number }
