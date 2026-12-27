import { queryOptions } from '@tanstack/react-query'
import { getJson } from '../api'
import { forForm } from '../lib/queryClient'
import type { MerchantProduct, MerchantProductSummary, Page, ShopProfileResponse } from './types'

/** Every one of the Merchant's Products. */
export const merchantProductsQuery = (token: string | undefined) =>
  queryOptions({
    queryKey: ['merchant', 'products'],
    queryFn: () => getJson<Page<MerchantProductSummary>>('/api/merchant/products?pageSize=100', token),
    enabled: token !== undefined,
  })

/** One Product to edit. */
export const merchantProductQuery = (id: string | undefined, token: string | undefined) =>
  queryOptions({
    queryKey: ['merchant', 'product', id],
    queryFn: () => getJson<MerchantProduct>(`/api/merchant/products/${id}`, token),
    enabled: Boolean(id) && token !== undefined,
    ...forForm,
  })

export const shopProfileQuery = (token: string | undefined) =>
  queryOptions({
    queryKey: ['merchant', 'shop'],
    queryFn: () => getJson<ShopProfileResponse>('/api/merchant/shop', token),
    enabled: token !== undefined,
    ...forForm,
  })
