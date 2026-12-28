import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { PackageXIcon } from 'lucide-react'
import { useParams } from 'react-router'
import { EmptyState, ErrorAlert, Loading } from '@/components/page'
import { Picture } from '@/components/picture'
import { ApiError } from '../api'
import { AddToCart } from '../buying/AddToCart'
import { errorMessage } from '../lib/forms'
import { formatPrice } from '../lib/price'
import { ProductCards } from './ProductCards'
import { availabilityQuery, productQuery, recommendationsQuery } from './queries'
import type { ProductDetail } from './types'

/** A Published Product: images, details, price and Availability. */
export function ProductPage() {
  const id = useParams().id!
  const { data: product, error } = useQuery(productQuery(id))

  if (error instanceof ApiError && error.status === 404) return <EmptyState icon={<PackageXIcon />}>This Product is not available.</EmptyState>
  if (!product) return error ? <ErrorAlert>{errorMessage(error)}</ErrorAlert> : <Loading />
  return (
    <div className="flex flex-col gap-16">
      <Product key={product.id} product={product} />
      <Recommendations productId={product.id} />
    </div>
  )
}

function Product({ product }: Readonly<{ product: ProductDetail }>) {
  // Not known yet, or not to be had now: the price shows without it, and the Cart checks it again anyway.
  const availability = useQuery(availabilityQuery([product.id])).data?.get(product.id)
  return (
    <article className="grid gap-8 md:grid-cols-2 lg:gap-12">
      <Gallery imageIds={product.imageIds} name={product.name} />
      <div className="flex flex-col gap-6">
        <header className="flex flex-col gap-2">
          <p className="text-sm text-muted-foreground">
            {product.category.name}
          </p>
          <h2 className="text-3xl font-semibold tracking-tight">{product.name}</h2>
        </header>
        <p className="text-muted-foreground">
          <span className="text-3xl font-semibold text-foreground tabular-nums">{formatPrice(product.price)}</span>
          {availability !== undefined && ' · '}
          {availability !== undefined && (availability > 0 ? `${availability} available` : 'Sold out')}
        </p>
        <AddToCart productId={product.id} availability={availability} />
        {product.description && <p className="leading-relaxed whitespace-pre-line text-muted-foreground">{product.description}</p>}
      </div>
    </article>
  )
}

/** Nothing at all until there is something to show: a Product page is complete without it. */
function Recommendations({ productId }: Readonly<{ productId: string }>) {
  const { data: products = [] } = useQuery(recommendationsQuery(productId))
  if (products.length === 0) return null

  return (
    <section aria-labelledby="recommendations" className="flex flex-col gap-6">
      <h3 id="recommendations" className="text-xl font-semibold tracking-tight">
        You may also like
      </h3>
      <ProductCards products={products} />
    </section>
  )
}

/** The chosen image large, and every image as a thumbnail to choose from. */
function Gallery({ imageIds, name }: Readonly<{ imageIds: ProductDetail['imageIds']; name: string }>) {
  const [shown, setShown] = useState(0)
  return (
    <div className="flex flex-col gap-3">
      <Picture imageId={imageIds[shown]} sizes="(min-width: 768px) 50vw, 100vw" alt={name} className="w-full rounded-4xl" />
      {imageIds.length > 1 && (
        <div className="flex flex-wrap gap-2">
          {imageIds.map((imageId, i) => (
            <button
              key={imageId}
              type="button"
              aria-label={`Show image ${i + 1}`}
              aria-pressed={i === shown}
              onClick={() => setShown(i)}
              className="rounded-2xl ring-offset-2 ring-offset-background outline-none focus-visible:ring-3 focus-visible:ring-ring/30 aria-pressed:ring-2 aria-pressed:ring-brand"
            >
              <Picture imageId={imageId} sizes="4rem" className="size-16" />
            </button>
          ))}
        </div>
      )}
    </div>
  )
}
