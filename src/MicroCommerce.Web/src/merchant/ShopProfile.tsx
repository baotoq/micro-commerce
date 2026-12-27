import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { ErrorAlert, Loading } from '@/components/page'
import { ApiError, sendJson } from '../api'
import { errorMessage, fieldErrors } from '../lib/forms'
import { meQuery, useSession } from '../session'
import { shopProfileQuery } from './queries'
import { ShopForm, type ShopFormValues } from './ShopForm'
import type { ShopProfileResponse } from './types'

/** The Merchant edits its Shop name, description and Pickup Address. */
export function ShopProfile() {
  const { token } = useSession()
  const queryClient = useQueryClient()
  const { data: shop, error: loadError } = useQuery(shopProfileQuery(token))
  const save = useMutation({
    mutationFn: (body: Omit<ShopFormValues, 'description'> & { description: string | null; version: number }) =>
      sendJson<ShopProfileResponse>('/api/merchant/shop', { token, method: 'PUT', body }),
    onSuccess: (saved) => {
      queryClient.setQueryData(shopProfileQuery(token).queryKey, saved)
      toast.success('Saved.')
      // The Account carries the Shop's name, which the Merchant Centre shows.
      void queryClient.invalidateQueries({ queryKey: meQuery(token).queryKey })
    },
  })

  if (!shop) return loadError ? <ErrorAlert>{errorMessage(loadError)}</ErrorAlert> : <Loading />

  const { error } = save
  const message =
    error instanceof ApiError && error.type === 'shop-version-conflict'
      ? 'Your Shop changed elsewhere. Reload the page and try again.'
      : error instanceof ApiError && error.type === 'shop-name-taken'
        ? 'That Shop name is taken. Try another one.'
        : error && !(error instanceof ApiError && error.status === 400)
          ? errorMessage(error)
          : null

  return (
    <section className="flex flex-col gap-6">
      <h3 className="text-lg font-semibold tracking-tight">Shop profile</h3>
      {message && <ErrorAlert>{message}</ErrorAlert>}
      <ShopForm
        key={shop.version}
        initial={{ shopName: shop.shopName, description: shop.description ?? '', pickupAddress: shop.pickupAddress }}
        submitLabel="Save"
        errors={fieldErrors(error)}
        busy={save.isPending}
        onSubmit={(v) => save.mutate({ ...v, description: v.description || null, version: shop.version })}
      />
    </section>
  )
}
