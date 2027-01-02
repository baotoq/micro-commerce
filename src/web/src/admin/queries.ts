import { keepPreviousData, queryOptions } from '@tanstack/react-query'
import { getJson } from '../api'
import type { Order, RefundCause } from '../buying/types'
import { forForm } from '../lib/queryClient'
import { productsParams } from '../shop/queries'
import type { Page } from '../shop/types'
import type { AdminProduct, AdminProductSummary, Stock } from './types'

/** Every Product, in every status, newest first. */
export const adminProductsQuery = (page: number, token: string | undefined) =>
  queryOptions({
    queryKey: ['admin', 'products', page],
    queryFn: () => getJson<Page<AdminProductSummary>>(`/api/catalog/admin/products?page=${page}`, token),
    enabled: token !== undefined,
    placeholderData: keepPreviousData,
  })

/** One Product to edit. */
export const adminProductQuery = (id: string | undefined, token: string | undefined) =>
  queryOptions({
    queryKey: ['admin', 'product', id],
    queryFn: () => getJson<AdminProduct>(`/api/catalog/admin/products/${id}`, token),
    enabled: Boolean(id) && token !== undefined,
    ...forForm,
  })

const getStock = (productIds: string[], token: string | undefined) =>
  getJson<Stock[]>(`/api/inventory/admin/stock?${productsParams(productIds)}`, token)

/** What is on hand of each Product, by its ID. */
export const stockQuery = (productIds: string[], token: string | undefined) =>
  queryOptions({
    queryKey: ['admin', 'stock', productIds],
    queryFn: () => getStock(productIds, token),
    enabled: productIds.length > 0 && token !== undefined,
    select: (rows) => new Map(rows.map((row) => [row.productId, row.stock])),
  })

/** One Product's stock to change. */
export const stockFormQuery = (productId: string, token: string | undefined) =>
  queryOptions({
    queryKey: ['admin', 'stock-form', productId],
    queryFn: async () => (await getStock([productId], token))[0]!,
    enabled: token !== undefined,
    ...forForm,
  })

/** Every Order, or those with one status, newest first. */
export const adminOrdersQuery = (status: string, page: number, token: string | undefined) =>
  queryOptions({
    queryKey: ['admin', 'orders', status, page],
    queryFn: () => {
      const params = new URLSearchParams({ page: String(page) })
      if (status) params.set('status', status)
      return getJson<Page<Order>>(`/api/checkout/admin/orders?${params}`, token)
    },
    enabled: token !== undefined,
    placeholderData: keepPreviousData,
  })

type AdminRefund = {
  id: string
  orderId: string
  amount: number
  orderTotal: number
  cause: RefundCause
  requestedAt: string
  completedAt: string | null
}

/** Every Refund, newest first. */
export const adminRefundsQuery = (page: number, token: string | undefined) =>
  queryOptions({
    queryKey: ['admin', 'refunds', page],
    queryFn: () => getJson<Page<AdminRefund>>(`/api/payment/refunds?page=${page}`, token),
    enabled: token !== undefined,
    placeholderData: keepPreviousData,
  })
