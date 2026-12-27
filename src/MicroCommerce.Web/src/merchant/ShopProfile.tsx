import { useEffect, useState } from 'react'
import { toast } from 'sonner'
import { ErrorAlert, Loading } from '@/components/page'
import { ApiError, getJson, sendJson } from '../api'
import { errorMessage, fieldErrors } from '../lib/forms'
import { useSession } from '../session'
import { ShopForm, type ShopFormValues } from './ShopForm'

type ShopProfileResponse = ShopFormValues & { merchantId: string; description: string | null; version: number }

/** The Merchant edits its Shop name, description and Pickup Address. */
export function ShopProfile() {
  const { token, reloadMe } = useSession()
  const [shop, setShop] = useState<ShopProfileResponse | null>(null)
  const [error, setError] = useState<unknown>(null)
  const [busy, setBusy] = useState(false)

  useEffect(() => {
    if (!token) return
    getJson<ShopProfileResponse>('/api/merchant/shop', token).then(setShop, setError)
  }, [token])

  if (!shop) return error ? <ErrorAlert>{errorMessage(error)}</ErrorAlert> : <Loading />

  const save = async (values: ShopFormValues) => {
    setBusy(true)
    setError(null)
    try {
      const updated = await sendJson<ShopProfileResponse>('/api/merchant/shop', {
        token,
        method: 'PUT',
        body: { ...values, description: values.description || null, version: shop.version },
      })
      setShop(updated)
      toast.success('Saved.')
      reloadMe()
    } catch (e) {
      setError(e)
    } finally {
      setBusy(false)
    }
  }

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
        busy={busy}
        onSubmit={(v) => void save(v)}
      />
    </section>
  )
}
