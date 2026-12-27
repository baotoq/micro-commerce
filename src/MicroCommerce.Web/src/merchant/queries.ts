import { keepPreviousData, queryOptions } from '@tanstack/react-query'
import { getJson } from '../api'
import { forForm } from '../lib/queryClient'
import type { FlashSale, MerchantProduct, MerchantProductSummary, Page, ShopProfileResponse, Traffic, Voucher } from './types'

/** Every one of the Merchant's Products. */
export const merchantProductsQuery = (token: string | undefined) =>
  queryOptions({
    queryKey: ['merchant', 'products'],
    queryFn: () => getJson<Page<MerchantProductSummary>>('/api/merchant/products?pageSize=100', token),
    enabled: token !== undefined,
  })

/** One Product to edit, or to choose Variants of. */
export const merchantProductQuery = (id: string | undefined, token: string | undefined) =>
  queryOptions({
    queryKey: ['merchant', 'product', id],
    queryFn: () => getJson<MerchantProduct>(`/api/merchant/products/${id}`, token),
    enabled: Boolean(id) && token !== undefined,
    ...forForm,
  })

export const flashSalesQuery = (token: string | undefined) =>
  queryOptions({
    queryKey: ['merchant', 'flash-sales'],
    queryFn: () => getJson<Page<FlashSale>>('/api/merchant/flash-sales?pageSize=50', token),
    enabled: token !== undefined,
  })

export const vouchersQuery = (token: string | undefined) =>
  queryOptions({
    queryKey: ['merchant', 'vouchers'],
    queryFn: () => getJson<Page<Voucher>>('/api/merchant/vouchers?pageSize=100', token),
    enabled: token !== undefined,
  })

export const shopProfileQuery = (token: string | undefined) =>
  queryOptions({
    queryKey: ['merchant', 'shop'],
    queryFn: () => getJson<ShopProfileResponse>('/api/merchant/shop', token),
    enabled: token !== undefined,
    ...forForm,
  })

export const trafficQuery = (days: number, token: string | undefined) =>
  queryOptions({
    queryKey: ['merchant', 'traffic', days],
    queryFn: () => getJson<Traffic>(`/api/merchant/traffic?days=${days}`, token),
    enabled: token !== undefined,
    placeholderData: keepPreviousData,
  })
