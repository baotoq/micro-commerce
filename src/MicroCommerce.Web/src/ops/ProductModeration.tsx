import { useState, type FormEvent } from 'react'
import { queryOptions, useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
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
import type { MerchantProduct } from '../merchant/types'
import { useSession } from '../session'

type OperatorProduct = MerchantProduct & { merchantId: string; shopName: string | null }

const operatorProductQuery = (id: string, token: string | undefined) =>
  queryOptions({ queryKey: ['ops', 'product', id], queryFn: () => getJson<OperatorProduct>(`/api/ops/products/${id}`, token), enabled: id !== '' })

/** Platform Operators look up any Product by ID and remove it from the Marketplace (User Story 7). */
export function ProductModeration() {
  const { token } = useSession()
  const [id, setId] = useState('')
  const [lookedUp, setLookedUp] = useState('')
  const queryClient = useQueryClient()
  const { data: product, error, refetch } = useQuery(operatorProductQuery(lookedUp, token))
  const remove = useMutation({
    mutationFn: (productId: string) => sendJson<OperatorProduct>(`/api/ops/products/${productId}/remove`, { token }),
    onSuccess: (removed) => queryClient.setQueryData(operatorProductQuery(lookedUp, token).queryKey, removed),
  })

  const lookUp = (e: FormEvent) => {
    e.preventDefault()
    remove.reset()
    if (id.trim() === lookedUp) void refetch()
    else setLookedUp(id.trim())
  }

  const notFound = error instanceof ApiError && error.status === 404
  const failure = remove.error ?? error
  const message = notFound ? 'No Product has that ID.' : failure && errorMessage(failure)

  return (
    <section className="flex max-w-2xl flex-col gap-4">
      <h3 className="text-lg font-semibold tracking-tight">Products</h3>
      <form onSubmit={lookUp} className="flex gap-2">
        <Input aria-label="Product ID" placeholder="Product ID" className="font-mono" value={id} onChange={(e) => setId(e.target.value)} required />
        <Button type="submit">Look up</Button>
      </form>
      {message && <ErrorAlert>{message}</ErrorAlert>}
      {product && !notFound && (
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
                onConfirm={() => remove.mutate(product.id)}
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
