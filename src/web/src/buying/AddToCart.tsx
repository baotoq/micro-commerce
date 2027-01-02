import { useState } from 'react'
import { useMutation } from '@tanstack/react-query'
import { CircleCheckIcon, ShoppingCartIcon } from 'lucide-react'
import { useAuth } from 'react-oidc-context'
import { Link } from 'react-router'
import { ErrorAlert } from '@/components/page'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { sendJson } from '../api'
import { errorMessage } from '../lib/forms'
import { returnHere } from '../lib/returnPath'
import { useSession } from '../session'
import { useCartUpdates } from './queries'
import type { Cart } from './types'

/** Adds the Product to the Cart. A signed-out visitor signs in first, then comes back. */
export function AddToCart({ productId, availability }: Readonly<{ productId: string; availability: number | undefined }>) {
  const auth = useAuth()
  const { token } = useSession()
  const [quantity, setQuantity] = useState(1)
  const add = useMutation({
    mutationFn: () => sendJson<Cart>('/api/cart/lines', { token, body: { productId, quantity } }),
    ...useCartUpdates(),
  })

  if (!token) {
    return (
      <Button className="h-11 text-base" onClick={() => void auth.signinRedirect({ state: returnHere() })}>
        Sign in to buy
      </Button>
    )
  }

  return (
    <div className="flex flex-col gap-3">
      <div className="flex items-end gap-3">
        <label className="flex flex-col gap-2 text-sm font-medium">
          Quantity
          <Input
            type="number"
            min={1}
            max={99}
            className="h-11 w-20"
            value={quantity}
            onChange={(e) => setQuantity(e.target.valueAsNumber || 1)}
          />
        </label>
        <Button className="h-11 flex-1 text-base" onClick={() => add.mutate()} disabled={add.isPending || availability === 0}>
          <ShoppingCartIcon /> Add to Cart
        </Button>
      </div>
      {add.isSuccess && (
        <p role="status" className="flex items-center gap-1.5 text-sm">
          <CircleCheckIcon className="size-4 text-brand" /> Added.{' '}
          <Link to="/cart" className="font-medium underline underline-offset-4">
            View Cart
          </Link>
        </p>
      )}
      {add.error && <ErrorAlert>{errorMessage(add.error)}</ErrorAlert>}
    </div>
  )
}
