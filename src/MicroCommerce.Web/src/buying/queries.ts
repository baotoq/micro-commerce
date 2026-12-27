import { keepPreviousData, queryOptions, useQueryClient } from '@tanstack/react-query'
import { getJson } from '../api'
import type { Page } from '../marketplace/types'
import type { Cart, Checkout } from './types'

/** The Cart, shared by the header's count, the Cart page and the Checkout form. */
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

export const checkoutsQuery = (page: number, token: string | undefined) =>
  queryOptions({
    queryKey: ['checkouts', page],
    queryFn: () => getJson<Page<Checkout>>(`/api/checkouts?page=${page}`, token),
    enabled: token !== undefined,
    placeholderData: keepPreviousData,
  })

/** One Checkout. While it awaits payment it is read again at its deadline, then every 2 seconds until the server expires it. */
export const checkoutQuery = (id: string, token: string | undefined) =>
  queryOptions({
    queryKey: ['checkout', id],
    queryFn: () => getJson<Checkout>(`/api/checkouts/${id}`, token),
    enabled: token !== undefined,
    refetchInterval: ({ state: { data } }) => data?.status === 'AwaitingPayment' && Math.max(Date.parse(data.expiresAt) - Date.now(), 2000),
  })
