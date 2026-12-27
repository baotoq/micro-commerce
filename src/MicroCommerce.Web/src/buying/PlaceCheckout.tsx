import { useEffect, useState, type FormEvent } from 'react'
import { ShoppingCartIcon } from 'lucide-react'
import { Link, useNavigate } from 'react-router'
import { EmptyState, ErrorAlert, Loading } from '@/components/page'
import { Button } from '@/components/ui/button'
import { Card, CardContent } from '@/components/ui/card'
import { FieldLegend, FieldSet } from '@/components/ui/field'
import { Input } from '@/components/ui/input'
import { NativeSelect, NativeSelectOption } from '@/components/ui/native-select'
import { ApiError, getJson, sendJson } from '../api'
import { Field, errorMessage, fieldErrors } from '../lib/forms'
import { useSession } from '../session'
import { Totals } from './CartPage'
import { useCartCount } from './cartCount'
import { LineSummary } from './Checkouts'
import { provinces, type Cart, type Checkout, type DeliveryAddress } from './types'

/** Takes the Delivery Address and places a Checkout for the total shown (008). */
export function PlaceCheckout() {
  const { token } = useSession()
  const { setCount } = useCartCount()
  const navigate = useNavigate()
  const [cart, setCart] = useState<Cart | null>(null)
  const [address, setAddress] = useState<DeliveryAddress>({ recipientName: '', phone: '', street: '', ward: '', province: '' })
  const [error, setError] = useState<unknown>(null)
  const [busy, setBusy] = useState(false)

  useEffect(() => {
    if (!token) return
    let cancelled = false
    getJson<Cart>('/api/cart', token).then(
      (c) => !cancelled && setCart(c),
      (e: unknown) => !cancelled && setError(e),
    )
    return () => {
      cancelled = true
    }
  }, [token])

  if (!token) return <EmptyState icon={<ShoppingCartIcon />}>Sign in to check out.</EmptyState>
  if (!cart) return error ? <ErrorAlert>{errorMessage(error)}</ErrorAlert> : <Loading />

  const conflict = error instanceof ApiError ? error.type : undefined
  if (cart.lines.length === 0) {
    return (
      <EmptyState icon={<ShoppingCartIcon />}>
        Your Cart is empty. <Link to="/checkouts">See your Checkouts</Link>
      </EmptyState>
    )
  }

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    setBusy(true)
    setError(null)
    try {
      const checkout = await sendJson<Checkout>('/api/checkouts', { token, body: { deliveryAddress: address, expectedTotal: cart.total } })
      setCount(0)
      void navigate(`/checkouts/${checkout.id}`)
    } catch (e) {
      setError(e)
      // Prices or Availability may have moved: show the total the next try would confirm.
      await getJson<Cart>('/api/cart', token).then(setCart, () => {})
      setBusy(false)
    }
  }

  const errors = fieldErrors(error)
  const text = (part: Exclude<keyof DeliveryAddress, 'province'>, label: string, maxLength: number, autoComplete: string) => (
    <Field label={label} field={`deliveryAddress.${part}`} errors={errors}>
      <Input
        value={address[part]}
        onChange={(e) => setAddress({ ...address, [part]: e.target.value })}
        required
        maxLength={maxLength}
        autoComplete={autoComplete}
      />
    </Field>
  )

  return (
    <section className="flex flex-col gap-6">
      <h2 className="text-2xl font-semibold tracking-tight">Checkout</h2>
      {error !== null && (
        <ErrorAlert>
          {errorMessage(error)} {conflict === 'checkout-open' && <Link to="/checkouts">See the open Checkout</Link>}
          {conflict === 'cart-lines-not-buyable' && <Link to="/cart">Review your Cart</Link>}
        </ErrorAlert>
      )}
      <form onSubmit={(e) => void submit(e)} className="grid items-start gap-6 lg:grid-cols-[1fr_22rem]">
        <Card>
          <CardContent>
            <FieldSet>
              <FieldLegend>Delivery Address</FieldLegend>
              <div className="grid gap-4 sm:grid-cols-2">
                {text('recipientName', 'Recipient name', 100, 'name')}
                {text('phone', 'Phone', 20, 'tel')}
              </div>
              {text('street', 'Street', 200, 'street-address')}
              <div className="grid gap-4 sm:grid-cols-2">
                {text('ward', 'Ward', 100, 'address-level3')}
                <Field label="Province" field="deliveryAddress.province" errors={errors}>
                  <NativeSelect className="w-full" value={address.province} onChange={(e) => setAddress({ ...address, province: e.target.value })} required>
                    <NativeSelectOption value="">Choose a province</NativeSelectOption>
                    {provinces.map((p) => (
                      <NativeSelectOption key={p}>{p}</NativeSelectOption>
                    ))}
                  </NativeSelect>
                </Field>
              </div>
            </FieldSet>
          </CardContent>
        </Card>
        <Card className="lg:sticky lg:top-24">
          <CardContent className="flex flex-col gap-5">
            {[...Map.groupBy(cart.lines, (line) => line.shopName)].map(([shopName, lines]) => (
              <section key={lines[0]!.shopId ?? 'unavailable'} className="flex flex-col gap-2">
                <h3 className="font-medium">{shopName ?? 'No longer available'}</h3>
                <LineSummary lines={lines.map((line) => ({ ...line, total: line.lineTotal }))} />
              </section>
            ))}
            <Totals items={cart.itemsTotal} shipping={cart.shippingTotal} total={cart.total} />
            <Button type="submit" className="h-10" disabled={busy}>
              Place Checkout
            </Button>
          </CardContent>
        </Card>
      </form>
    </section>
  )
}
