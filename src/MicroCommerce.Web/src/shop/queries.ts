import { keepPreviousData, queryOptions } from '@tanstack/react-query'
import { getJson } from '../api'
import type { CategoryNode } from './categories'
import type { Page, ProductCard, ProductDetail } from './types'

const PAGE_SIZE = 20

export type ProductFilter = { query?: string; categoryId?: string }

export const productsQuery = (filter: ProductFilter, page: number) =>
  queryOptions({
    queryKey: ['shop', 'products', filter, page],
    queryFn: () => {
      const params = new URLSearchParams({ page: String(page), pageSize: String(PAGE_SIZE) })
      for (const [name, value] of Object.entries(filter)) if (value) params.set(name, value)
      return getJson<Page<ProductCard>>(`/api/shop/products?${params}`)
    },
    // The last Products stay while the next ones load, so the page doesn't jump.
    placeholderData: keepPreviousData,
  })

export const productQuery = (id: string) =>
  queryOptions({ queryKey: ['shop', 'product', id], queryFn: () => getJson<ProductDetail>(`/api/shop/products/${id}`) })

/** The public Category tree. It rarely changes, so it isn't read again on every page. */
export const categoriesQuery = queryOptions({
  queryKey: ['shop', 'categories'],
  queryFn: () => getJson<CategoryNode[]>('/api/shop/categories'),
  staleTime: 5 * 60_000,
})
