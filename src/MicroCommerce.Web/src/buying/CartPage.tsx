import { useEffect, useState } from 'react'
import { ShoppingCartIcon, Trash2Icon } from 'lucide-react'
import { Link } from 'react-router'
import { ButtonLink } from '@/components/button-link'
import { EmptyState, ErrorAlert, Loading } from '@/components/page'
import { Picture } from '@/components/picture'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardHeader } from '@/components/ui/card'
import { Input } from '@/components/ui/input'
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

  if (!token) return <EmptyState icon={<ShoppingCartIcon />}>Sign in to see your Cart.</EmptyState>
  if (!cart) return error ? <ErrorAlert>{error}</ErrorAlert> : <Loading />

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
    <section className="flex flex-col gap-6">
      <h2 className="text-2xl font-semibold tracking-tight">Cart</h2>
      {error && <ErrorAlert>{error}</ErrorAlert>}
      {cart.lines.length === 0 ? (
        <EmptyState icon={<ShoppingCartIcon />}>
          Your Cart is empty. <Link to="/">Browse Products</Link>
        </EmptyState>
      ) : (
        <div className="grid items-start gap-6 lg:grid-cols-[1fr_20rem]">
          <div className="flex flex-col gap-6">
            {[...Map.groupBy(cart.lines, (line) => line.shopId)].map(([shopId, lines]) => (
              <Card key={shopId ?? 'unavailable'}>
                <CardHeader>
                  <h3 className="font-medium">
                    {shopId ? (
                      <Link to={`/shops/${shopId}`} className="underline-offset-4 hover:underline">
                        {lines[0]!.shopName}
                      </Link>
                    ) : (
                      'No longer available'
                    )}
                  </h3>
                </CardHeader>
                <CardContent>
                  <CartLines lines={lines} busy={busy} onChange={(line, quantity) => void change(line, quantity)} />
                </CardContent>
              </Card>
            ))}
          </div>
          <Card className="lg:sticky lg:top-24">
            <CardContent className="flex flex-col gap-4">
              <Totals items={cart.itemsTotal} shipping={cart.shippingTotal} total={cart.total} />
              {cart.lines.some((l) => l.reason) ? (
                <p className="text-sm text-destructive">Fix the marked lines to continue.</p>
              ) : (
                <ButtonLink to="/checkout" className="h-10">
                  Go to Checkout
                </ButtonLink>
              )}
            </CardContent>
          </Card>
        </div>
      )}
    </section>
  )
}

function CartLines({ lines, busy, onChange }: { lines: CartLine[]; busy: boolean; onChange: (line: CartLine, quantity: number | null) => void }) {
  return (
    <ul className="divide-y">
      {lines.map((line) => {
        const name = line.productName ?? 'Unavailable Product'
        return (
          <li key={line.variantId} className="flex gap-4 py-4 first:pt-0 last:pb-0">
            <Picture src={line.coverImageUrl} className="size-20" />
            <div className="flex min-w-0 flex-1 flex-wrap items-start justify-between gap-x-4 gap-y-3">
              <div className="flex min-w-32 flex-1 flex-col gap-1">
                {line.productId ? (
                  <Link to={`/products/${line.productId}`} className="font-medium underline-offset-4 hover:underline">
                    {name}
                  </Link>
                ) : (
                  <span className="font-medium">{name}</span>
                )}
                {line.optionValues.length > 0 && <span className="text-muted-foreground">{line.optionValues.join(' / ')}</span>}
                {line.unitPrice !== null && <span className="text-muted-foreground tabular-nums">{formatPrice(line.unitPrice)} each</span>}
                {line.reason && <span className="text-destructive">{reasonText(line.reason, line)}</span>}
              </div>
              <div className="flex items-center gap-2">
                <QuantityInput name={name} line={line} disabled={busy} onChange={(quantity) => onChange(line, quantity)} />
                <span className="w-20 text-right font-semibold tabular-nums">{line.lineTotal !== null && formatPrice(line.lineTotal)}</span>
                <Button variant="ghost" size="icon" aria-label={`Remove ${name}`} disabled={busy} onClick={() => onChange(line, null)}>
                  <Trash2Icon />
                </Button>
              </div>
            </div>
          </li>
        )
      })}
    </ul>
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
    <Input
      // Starts over from the saved quantity after every change.
      key={line.quantity}
      type="number"
      className="w-16"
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
    <dl className="grid grid-cols-[1fr_auto] gap-y-2 text-sm tabular-nums [&_dd]:text-right [&_dt]:text-muted-foreground">
      <dt>Items</dt>
      <dd>{formatPrice(items)}</dd>
      <dt>Shipping Fee</dt>
      <dd>{formatPrice(shipping)}</dd>
      <dt className="border-t pt-3 text-base font-medium text-foreground!">Total</dt>
      <dd className="border-t pt-3 text-base font-semibold">{formatPrice(total)}</dd>
    </dl>
  )
}
