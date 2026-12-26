import { useState } from 'react'
import { useAuth } from 'react-oidc-context'
import { Link } from 'react-router'
import { sendJson } from '../api'
import { errorMessage } from '../lib/forms'
import { returnHere } from '../lib/returnPath'
import { useSession } from '../session'
import { useCartCount } from './cartCount'
import type { Cart } from './types'

/** Adds the chosen Variant to the Cart. A signed-out visitor signs in first, then comes back. */
export function AddToCart({ variantId, availability }: { variantId: string; availability: number }) {
  const auth = useAuth()
  const { token } = useSession()
  const { setCount } = useCartCount()
  const [quantity, setQuantity] = useState(1)
  const [busy, setBusy] = useState(false)
  const [added, setAdded] = useState(false)
  const [error, setError] = useState<string | null>(null)

  if (!token) return <button onClick={() => void auth.signinRedirect({ state: returnHere() })}>Sign in to buy</button>

  const add = async () => {
    setBusy(true)
    setAdded(false)
    setError(null)
    try {
      const cart = await sendJson<Cart>('/api/cart/lines', { token, body: { variantId, quantity } })
      setCount(cart.lines.length)
      setAdded(true)
    } catch (e) {
      setError(errorMessage(e))
    }
    setBusy(false)
  }

  return (
    <div>
      <label>
        Quantity{' '}
        <input type="number" min={1} max={99} value={quantity} onChange={(e) => setQuantity(e.target.valueAsNumber || 1)} />
      </label>{' '}
      <button onClick={() => void add()} disabled={busy || availability === 0}>
        Add to Cart
      </button>
      {added && (
        <p role="status">
          Added. <Link to="/cart">View Cart</Link>
        </p>
      )}
      {error && <p role="alert">{error}</p>}
    </div>
  )
}
