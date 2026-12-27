import { useEffect, useState } from 'react'
import { Link } from 'react-router'
import { getJson, sendJson } from '../api'
import { errorMessage } from '../lib/forms'
import { formatPrice } from '../lib/price'
import { useSession } from '../session'
import { useCartCount } from './cartCount'
import type { Cart, CartLine, CartLineReason } from './types'

function reasonText(reason: CartLineReason, line: CartLine): string {
  switch (reason) {
    case 'Unavailable':
      return 'No longer available. Remove it to continue.'
    case 'NotEnoughAvailable':
      return line.availability === 0 ? 'Sold out.' : `Only ${line.availability} available.`
    case 'FlashSaleLimit':
      return line.availability === 0 ? "You can't buy more of it at the Flash Sale price." : `Only ${line.availability} for you at the Flash Sale price.`
    case 'OwnMerchant':
      return "You can't buy from your own Shop."
    case 'TotalTooLarge':
      return 'This line takes the total past the largest amount allowed.'
  }
}

/** The signed-in Buyer's Cart, read live and grouped by Shop (006). */
export function CartPage() {
  const { token } = useSession()
  const { setCount } = useCartCount()
  const [cart, setCart] = useState<Cart | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)

  useEffect(() => {
    if (!token) return
    let cancelled = false
    getJson<Cart>('/api/cart', token).then(
      (c) => !cancelled && setCart(c),
      (e: unknown) => !cancelled && setError(errorMessage(e)),
    )
    return () => {
      cancelled = true
    }
  }, [token])

  const lineCount = cart?.lines.length
  useEffect(() => {
    if (lineCount !== undefined) setCount(lineCount)
  }, [lineCount, setCount])

  if (!token) return <p>Sign in to see your Cart.</p>
  if (!cart) return error ? <p role="alert">{error}</p> : <p>Loading…</p>

  const change = async (line: CartLine, quantity: number | null) => {
    setBusy(true)
    setError(null)
    try {
      const path = `/api/cart/lines/${line.variantId}`
      setCart(await sendJson<Cart>(path, quantity === null ? { token, method: 'DELETE' } : { token, method: 'PUT', body: { quantity } }))
    } catch (e) {
      setError(errorMessage(e))
      // Another tab may have changed the Cart: show what it holds now.
      await getJson<Cart>('/api/cart', token).then(setCart, () => {})
    }
    setBusy(false)
  }

  return (
    <section>
      <h2>Cart</h2>
      {error && <p role="alert">{error}</p>}
      {cart.lines.length === 0 ? (
        <p>
          Your Cart is empty. <Link to="/">Browse Products</Link>
        </p>
      ) : (
        <>
          {[...Map.groupBy(cart.lines, (line) => line.shopId)].map(([shopId, lines]) => (
            <section key={shopId ?? 'unavailable'}>
              <h3>{shopId ? <Link to={`/shops/${shopId}`}>{lines[0]!.shopName}</Link> : 'No longer available'}</h3>
              <CartLines lines={lines} busy={busy} onChange={(line, quantity) => void change(line, quantity)} />
            </section>
          ))}
          <Totals items={cart.itemsTotal} shipping={cart.shippingTotal} total={cart.total} />
          {cart.lines.some((l) => l.reason) ? <p>Fix the marked lines to continue.</p> : <Link to="/checkout">Go to Checkout</Link>}
        </>
      )}
    </section>
  )
}

function CartLines({ lines, busy, onChange }: { lines: CartLine[]; busy: boolean; onChange: (line: CartLine, quantity: number | null) => void }) {
  return (
    <table>
      <thead>
        <tr>
          <th></th>
          <th>Product</th>
          <th>Price</th>
          <th>Quantity</th>
          <th>Total</th>
          <th></th>
        </tr>
      </thead>
      <tbody>
        {lines.map((line) => {
          const name = line.productName ?? 'Unavailable Product'
          return (
            <tr key={line.variantId}>
              <td>{line.coverImageUrl && <img src={line.coverImageUrl} alt="" width={64} height={64} style={{ objectFit: 'cover' }} />}</td>
              <td>
                {line.productId ? <Link to={`/products/${line.productId}`}>{name}</Link> : name}
                {line.optionValues.length > 0 && ` (${line.optionValues.join(' / ')})`}
                {line.reason && <small style={{ display: 'block', color: 'crimson' }}>{reasonText(line.reason, line)}</small>}
              </td>
              <td>{line.unitPrice !== null && formatPrice(line.unitPrice)}</td>
              <td>
                <QuantityInput name={name} line={line} disabled={busy} onChange={(quantity) => onChange(line, quantity)} />
              </td>
              <td>{line.lineTotal !== null && formatPrice(line.lineTotal)}</td>
              <td>
                <button aria-label={`Remove ${name}`} disabled={busy} onClick={() => onChange(line, null)}>
                  Remove
                </button>
              </td>
            </tr>
          )
        })}
      </tbody>
    </table>
  )
}

/** Saves when the Buyer leaves the field or presses Enter, not on every keystroke. */
function QuantityInput({ name, line, disabled, onChange }: { name: string; line: CartLine; disabled: boolean; onChange: (quantity: number) => void }) {
  const commit = (input: HTMLInputElement) => {
    if (input.valueAsNumber === line.quantity) return
    if (input.value !== '' && input.reportValidity()) onChange(input.valueAsNumber)
    else input.value = String(line.quantity)
  }

  return (
    <input
      // Starts over from the saved quantity after every change.
      key={line.quantity}
      type="number"
      aria-label={`Quantity of ${name}`}
      min={1}
      max={99}
      defaultValue={line.quantity}
      disabled={disabled}
      onBlur={(e) => commit(e.currentTarget)}
      onKeyDown={(e) => e.key === 'Enter' && e.currentTarget.blur()}
    />
  )
}

export function Totals({ items, shipping, total }: { items: number; shipping: number; total: number }) {
  return (
    <dl>
      <dt>Items</dt>
      <dd>{formatPrice(items)}</dd>
      <dt>Shipping Fee</dt>
      <dd>{formatPrice(shipping)}</dd>
      <dt>Total</dt>
      <dd>
        <strong>{formatPrice(total)}</strong>
      </dd>
    </dl>
  )
}
