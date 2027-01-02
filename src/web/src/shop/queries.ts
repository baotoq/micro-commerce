import { keepPreviousData, queryOptions } from '@tanstack/react-query'
import { getJson } from '../api'
import { visitorId } from '../lib/visitor'
import type { CategoryNode } from './categories'
import type { Availability, Page, ProductCard, ProductDetail } from './types'

const PAGE_SIZE = 20

export type ProductFilter = { query?: string; categoryId?: string }

export const productsQuery = (filter: ProductFilter, page: number) =>
  queryOptions({
    queryKey: ['shop', 'products', filter, page],
    queryFn: () => {
      const params = new URLSearchParams({ page: String(page), pageSize: String(PAGE_SIZE) })
      for (const [name, value] of Object.entries(filter)) if (value) params.set(name, value)
      return getJson<Page<ProductCard>>(
        `/api/catalog/shop/products?${params}`,
        undefined,
        filter.query ? { 'Visitor-Id': visitorId() } : {},
      )
    },
    // The last Products stay while the next ones load, so the page doesn't jump.
    placeholderData: keepPreviousData,
  })

export const productQuery = (id: string) =>
  queryOptions({ queryKey: ['shop', 'product', id], queryFn: () => getJson<ProductDetail>(`/api/catalog/shop/products/${id}`) })

/** A few other Products that a Buyer of this one may like. */
export const recommendationsQuery = (id: string) =>
  queryOptions({
    queryKey: ['shop', 'recommendations', id],
    queryFn: () => getJson<ProductCard[]>(`/api/catalog/shop/products/${id}/recommendations`),
  })

/**
 * How many of each Product can be bought now, by its ID. Inventory answers this and Catalog the rest, so a page shows its
 * Products without waiting for it, and also when it doesn't come.
 */
export const availabilityQuery = (productIds: string[]) =>
  queryOptions({
    queryKey: ['shop', 'availability', productIds],
    queryFn: () => getJson<Availability[]>(`/api/inventory/availability?${productsParams(productIds)}`),
    enabled: productIds.length > 0,
    select: (rows) => new Map(rows.map((row) => [row.productId, row.availability])),
  })

export const productsParams = (productIds: string[]) => new URLSearchParams(productIds.map((id) => ['productIds', id]))

/** The public Category tree. It rarely changes, so it isn't read again on every page. */
export const categoriesQuery = queryOptions({
  queryKey: ['shop', 'categories'],
  queryFn: () => getJson<CategoryNode[]>('/api/catalog/shop/categories'),
  staleTime: 5 * 60_000,
})
