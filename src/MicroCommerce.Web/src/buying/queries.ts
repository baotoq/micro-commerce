import { keepPreviousData, queryOptions, useQueryClient } from '@tanstack/react-query'
import { getJson, sendJson } from '../api'
import type { Page } from '../marketplace/types'
import type { Cart, Checkout, CheckoutPreview, VoucherChoice } from './types'

/** The Cart, shared by the header's count, the Cart page and the Checkout form. */
export const cartQuery = (token: string | undefined) =>
  queryOptions({ queryKey: ['cart'], queryFn: () => getJson<Cart>('/api/cart', token), enabled: token !== undefined })

export const previewCheckout = (vouchers: VoucherChoice[], token: string | undefined) =>
  sendJson<CheckoutPreview>('/api/checkouts/preview', { token, body: { vouchers } })

/** What the Cart costs with the Vouchers applied to it. Its key starts with the Cart's, so whatever makes the Cart stale does the same to it. */
export const previewQuery = (vouchers: VoucherChoice[], token: string | undefined) =>
  queryOptions({
    queryKey: [...cartQuery(token).queryKey, 'preview', vouchers],
    queryFn: () => previewCheckout(vouchers, token),
    enabled: token !== undefined && vouchers.length > 0,
  })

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

export const checkoutsQuery = (page: number, token: string | undefined) =>
  queryOptions({
    queryKey: ['checkouts', page],
    queryFn: () => getJson<Page<Checkout>>(`/api/checkouts?page=${page}`, token),
    enabled: token !== undefined,
    placeholderData: keepPreviousData,
  })

/** How soon a Checkout can have changed by itself, or false when it can't. */
function nextChange({ status, expiresAt, attempts, refunds }: Checkout) {
  // The payment provider answers when it wants.
  if (refunds.some((r) => !r.completedAt) || attempts.at(-1)?.status === 'InProgress') return 2000
  if (status === 'AwaitingPayment') return Math.max(Date.parse(expiresAt) - Date.now(), 2000)
  // A payment may still arrive too late, and is then refunded.
  return status === 'Expired' && attempts.length > 0 && refunds.length === 0 && 5000
}

/** One Checkout. It is read again while a payment or a Refund is on its way, and from its deadline on until the server expires it. */
export const checkoutQuery = (id: string, token: string | undefined) =>
  queryOptions({
    queryKey: ['checkout', id],
    queryFn: () => getJson<Checkout>(`/api/checkouts/${id}`, token),
    enabled: token !== undefined,
    refetchInterval: ({ state: { data } }) => data !== undefined && nextChange(data),
  })
