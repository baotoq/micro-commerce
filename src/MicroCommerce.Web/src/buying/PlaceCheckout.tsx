import { useEffect, useState, type FormEvent } from 'react'
import { Link, useNavigate } from 'react-router'
import { ApiError, getJson, sendJson } from '../api'
import { Field, errorMessage, fieldErrors } from '../lib/forms'
import { formatPrice } from '../lib/price'
import { useSession } from '../session'
import { Totals } from './CartPage'
import { useCartCount } from './cartCount'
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

  if (!token) return <p>Sign in to check out.</p>
  if (!cart) return error ? <p role="alert">{errorMessage(error)}</p> : <p>Loading…</p>

  const conflict = error instanceof ApiError ? error.type : undefined
  if (cart.lines.length === 0) {
    return (
      <p>
        Your Cart is empty. <Link to="/checkouts">See your Checkouts</Link>
      </p>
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
      <input
        value={address[part]}
        onChange={(e) => setAddress({ ...address, [part]: e.target.value })}
        required
        maxLength={maxLength}
        autoComplete={autoComplete}
      />
    </Field>
  )

  return (
    <section>
      <h2>Checkout</h2>
      {error !== null && (
        <p role="alert">
          {errorMessage(error)} {conflict === 'checkout-open' && <Link to="/checkouts">See the open Checkout</Link>}
          {conflict === 'cart-lines-not-buyable' && <Link to="/cart">Review your Cart</Link>}
        </p>
      )}
      {[...Map.groupBy(cart.lines, (line) => line.shopName)].map(([shopName, lines]) => (
        <section key={lines[0]!.shopId ?? 'unavailable'}>
          <h3>{shopName ?? 'No longer available'}</h3>
          <ul>
            {lines.map((line) => (
              <li key={line.variantId}>
                {line.quantity} × {line.productName ?? 'Unavailable Product'}
                {line.optionValues.length > 0 && ` (${line.optionValues.join(' / ')})`}
                {line.lineTotal !== null && ` · ${formatPrice(line.lineTotal)}`}
              </li>
            ))}
          </ul>
        </section>
      ))}
      <Totals items={cart.itemsTotal} shipping={cart.shippingTotal} total={cart.total} />
      <form onSubmit={(e) => void submit(e)}>
        <fieldset>
          <legend>Delivery Address</legend>
          {text('recipientName', 'Recipient name', 100, 'name')}
          {text('phone', 'Phone', 20, 'tel')}
          {text('street', 'Street', 200, 'street-address')}
          {text('ward', 'Ward', 100, 'address-level3')}
          <Field label="Province" field="deliveryAddress.province" errors={errors}>
            <select value={address.province} onChange={(e) => setAddress({ ...address, province: e.target.value })} required>
              <option value="">Choose a province</option>
              {provinces.map((p) => (
                <option key={p}>{p}</option>
              ))}
            </select>
          </Field>
        </fieldset>
        <button type="submit" disabled={busy}>
          Place Checkout
        </button>
      </form>
    </section>
  )
}
