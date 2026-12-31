import { keepPreviousData, queryOptions, useQueryClient } from '@tanstack/react-query'
import { ApiError, getJson } from '../api'
import type { Page } from '../shop/types'
import type { Cart, Order, OrderStatus, Payment } from './types'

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
    queryFn: () => getJson<Page<Order>>(`/api/checkout/orders?page=${page}`, token),
    enabled: token !== undefined,
    placeholderData: keepPreviousData,
  })

/** One Order. It is read again from its deadline on until the server cancels it. */
export const orderQuery = (id: string, token: string | undefined) =>
  queryOptions({
    queryKey: ['order', id],
    queryFn: () => getJson<Order>(`/api/checkout/orders/${id}`, token),
    enabled: token !== undefined,
    refetchInterval: ({ state: { data } }) =>
      data?.status === 'AwaitingPayment' && Math.max(Date.parse(data.expiresAt) - Date.now(), 2000),
  })

/** How soon the payment of an Order in this status can have changed by itself, or false when it can't. */
function nextPaymentChange(payment: Payment | null, status: OrderStatus | undefined) {
  // Payment hears of an Order a moment after it was placed.
  if (!payment) return status === 'AwaitingPayment' && 1000
  const { attempts, refunds } = payment
  // The payment provider answers when it wants.
  if (refunds.some((r) => !r.completedAt) || attempts.at(-1)?.status === 'InProgress') return 2000
  // A payment may still arrive too late, and is then refunded.
  return status === 'Cancelled' && attempts.length > 0 && refunds.length === 0 && 5000
}

/** The payment of one Order, or null while Payment doesn't know the Order. It is read again while anything is on its way. */
export const paymentQuery = (orderId: string, token: string | undefined, status?: OrderStatus) =>
  queryOptions({
    queryKey: ['payment', orderId],
    queryFn: () =>
      getJson<Payment>(`/api/payment/payments/${orderId}`, token).catch((error: unknown) => {
        if (error instanceof ApiError && error.status === 404) return null
        throw error
      }),
    enabled: token !== undefined,
    refetchInterval: ({ state: { data } }) => data !== undefined && nextPaymentChange(data, status),
  })
