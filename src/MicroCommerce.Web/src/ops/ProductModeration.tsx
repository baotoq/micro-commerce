import { useState, type FormEvent } from 'react'
import { ConfirmButton } from '@/components/confirm'
import { ErrorAlert } from '@/components/page'
import { AuthPicture } from '@/components/picture'
import { Button } from '@/components/ui/button'
import { Card, CardContent } from '@/components/ui/card'
import { Input } from '@/components/ui/input'
import { ApiError, getJson, sendJson } from '../api'
import { errorMessage } from '../lib/forms'
import { formatPrice } from '../lib/price'
import { ProductStatus } from '../merchant/ProductList'
import type { MerchantProduct } from '../merchant/products'
import { useSession } from '../session'

type OperatorProduct = MerchantProduct & { merchantId: string; shopName: string | null }

/** Platform Operators look up any Product by ID and remove it from the Marketplace (User Story 7). */
export function ProductModeration() {
  const { token } = useSession()
  const [id, setId] = useState('')
  const [product, setProduct] = useState<OperatorProduct | null>(null)
  const [error, setError] = useState<string | null>(null)

  const lookUp = async (e: FormEvent) => {
    e.preventDefault()
    setError(null)
    setProduct(null)
    try {
      setProduct(await getJson<OperatorProduct>(`/api/ops/products/${id.trim()}`, token))
    } catch (err) {
      setError(err instanceof ApiError && err.status === 404 ? 'No Product has that ID.' : errorMessage(err))
    }
  }

  const remove = async () => {
    if (!product) return
    try {
      setProduct(await sendJson<OperatorProduct>(`/api/ops/products/${product.id}/remove`, { token }))
    } catch (err) {
      setError(errorMessage(err))
    }
  }

  return (
    <section className="flex max-w-2xl flex-col gap-4">
      <h3 className="text-lg font-semibold tracking-tight">Products</h3>
      <form onSubmit={(e) => void lookUp(e)} className="flex gap-2">
        <Input aria-label="Product ID" placeholder="Product ID" className="font-mono" value={id} onChange={(e) => setId(e.target.value)} required />
        <Button type="submit">Look up</Button>
      </form>
      {error && <ErrorAlert>{error}</ErrorAlert>}
      {product && (
        <Card>
          <CardContent className="flex flex-col gap-4">
            <header className="flex flex-wrap items-center gap-2">
              <h4 className="text-lg font-semibold">{product.name}</h4>
              <ProductStatus status={product.status} />
              <span className="ml-auto text-muted-foreground">Shop: {product.shopName ?? product.merchantId}</span>
            </header>
            {product.description && <p>{product.description}</p>}
            {product.images.length > 0 && (
              <div className="flex flex-wrap gap-2">
                {product.images.map((image) => (
                  <AuthPicture key={image.id} url={image.url} token={token} className="size-28" />
                ))}
              </div>
            )}
            <ul className="text-muted-foreground tabular-nums">
              {product.variants.map((v) => (
                <li key={v.id}>
                  {v.optionValues.join(' / ') || 'Default'}: {formatPrice(v.price)}, stock {v.stock}
                </li>
              ))}
            </ul>
            {product.status !== 'Removed' && (
              <ConfirmButton
                trigger={<Button variant="destructive" className="self-start" />}
                title={`Remove “${product.name}” from the Marketplace?`}
                description="This can’t be undone."
                action="Remove"
                onConfirm={() => void remove()}
              >
                Remove from the Marketplace
              </ConfirmButton>
            )}
          </CardContent>
        </Card>
      )}
    </section>
  )
}
