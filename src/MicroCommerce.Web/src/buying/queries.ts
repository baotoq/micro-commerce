import { keepPreviousData, queryOptions, useQueryClient } from '@tanstack/react-query'
import { getJson } from '../api'
import type { Page } from '../shop/types'
import type { Cart, Order } from './types'

/** The Cart, shared by the header's count, the Cart page and the checkout form. */
export const cartQuery = (token: string | undefined) =>
  queryOptions({ queryKey: ['cart'], queryFn: () => getJson<Cart>('/api/cart', token), enabled: token !== undefined })

/** For mutations that answer with the changed Cart: shows it, or what the Cart really holds when the change failed. */
export function useCartUpdates() {
  const queryClient = useQueryClient()
  const { queryKey } = cartQuery(undefined)
  return {
    // A read that is still under way would put the old Cart back.
    onMutate: () => queryClient.cancelQueries({ queryKey }),
    onSuccess: (cart: Cart) => void queryClient.setQueryData(queryKey, cart),
    onError: () => queryClient.invalidateQueries({ queryKey }),
  }
}

export const ordersQuery = (page: number, token: string | undefined) =>
  queryOptions({
    queryKey: ['orders', page],
    queryFn: () => getJson<Page<Order>>(`/api/orders?page=${page}`, token),
    enabled: token !== undefined,
    placeholderData: keepPreviousData,
  })

/** How soon an Order can have changed by itself, or false when it can't. */
function nextChange({ status, expiresAt, attempts, refunds }: Order) {
  // The payment provider answers when it wants.
  if (refunds.some((r) => !r.completedAt) || attempts.at(-1)?.status === 'InProgress') return 2000
  if (status === 'AwaitingPayment') return Math.max(Date.parse(expiresAt) - Date.now(), 2000)
  // A payment may still arrive too late, and is then refunded.
  return status === 'Cancelled' && attempts.length > 0 && refunds.length === 0 && 5000
}

/** One Order. It is read again while a payment or a Refund is on its way, and from its deadline on until the server cancels it. */
export const orderQuery = (id: string, token: string | undefined) =>
  queryOptions({
    queryKey: ['order', id],
    queryFn: () => getJson<Order>(`/api/orders/${id}`, token),
    enabled: token !== undefined,
    refetchInterval: ({ state: { data } }) => data !== undefined && nextChange(data),
  })
