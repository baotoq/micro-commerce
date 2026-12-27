import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { PackageXIcon } from 'lucide-react'
import { Link, useParams } from 'react-router'
import { EmptyState, ErrorAlert, Loading } from '@/components/page'
import { Picture } from '@/components/picture'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { ToggleGroup, ToggleGroupItem } from '@/components/ui/toggle-group'
import { ApiError } from '../api'
import { AddToCart } from '../buying/AddToCart'
import { errorMessage } from '../lib/forms'
import { formatPrice } from '../lib/price'
import { productQuery } from './queries'
import type { ProductDetail } from './types'

/** A Published Product: images, details, and each Variant's price and Availability. */
export function ProductPage() {
  const id = useParams().id!
  const { data: product, error } = useQuery(productQuery(id))

  if (error instanceof ApiError && error.status === 404) return <EmptyState icon={<PackageXIcon />}>This Product is not available.</EmptyState>
  if (!product) return error ? <ErrorAlert>{errorMessage(error)}</ErrorAlert> : <Loading />
  return <Product key={product.id} product={product} />
}

function Product({ product }: { product: ProductDetail }) {
  const [selected, setSelected] = useState(() => product.options.map((o) => o.values[0] ?? ''))
  const variant = product.variants.find((v) => v.optionValues.every((value, i) => value === selected[i]))

  return (
    <article className="grid gap-8 md:grid-cols-2 lg:gap-12">
      <Gallery images={product.images} name={product.name} />
      <div className="flex flex-col gap-6">
        <header className="flex flex-col gap-2">
          <p className="text-sm text-muted-foreground">
            {product.category.name} · Sold by{' '}
            <Link to={`/shops/${product.shop.id}`} className="font-medium text-foreground underline-offset-4 hover:underline">
              {product.shop.shopName}
            </Link>
          </p>
          <h2 className="text-3xl font-semibold tracking-tight">{product.name}</h2>
        </header>
        {variant && (
          <p className="text-muted-foreground">
            <span className="text-3xl font-semibold text-foreground tabular-nums">{formatPrice(variant.price)}</span>
            {` · ${variant.availability > 0 ? `${variant.availability} available` : 'Sold out'}`}
          </p>
        )}
        {product.options.map((option, i) => (
          <div key={option.name} className="flex flex-col gap-2">
            <span id={`option-${i}`} className="text-sm font-medium">
              {option.name}
            </span>
            <ToggleGroup
              aria-labelledby={`option-${i}`}
              variant="outline"
              className="flex-wrap"
              value={[selected[i] ?? '']}
              // Pressing the chosen value again would clear it; one value always stays chosen.
              onValueChange={([value]) => value !== undefined && setSelected(selected.map((s, j) => (j === i ? String(value) : s)))}
            >
              {option.values.map((value) => (
                <ToggleGroupItem key={value} value={value} className="px-4 aria-pressed:border-brand aria-pressed:bg-brand/10">
                  {value}
                </ToggleGroupItem>
              ))}
            </ToggleGroup>
          </div>
        ))}
        {variant && <AddToCart key={variant.id} variantId={variant.id} availability={variant.availability} />}
        {product.description && <p className="leading-relaxed whitespace-pre-line text-muted-foreground">{product.description}</p>}
        {product.variants.length > 1 && (
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead>Variant</TableHead>
                <TableHead className="text-right">Price</TableHead>
                <TableHead className="text-right">Availability</TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {product.variants.map((v) => (
                <TableRow key={v.id}>
                  <TableCell>{v.optionValues.join(' / ')}</TableCell>
                  <TableCell className="text-right tabular-nums">{formatPrice(v.price)}</TableCell>
                  <TableCell className="text-right tabular-nums">{v.availability > 0 ? v.availability : 'Sold out'}</TableCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
        )}
      </div>
    </article>
  )
}

/** The chosen image large, and every image as a thumbnail to choose from. */
function Gallery({ images, name }: { images: ProductDetail['images']; name: string }) {
  const [shown, setShown] = useState(0)
  return (
    <div className="flex flex-col gap-3">
      <Picture src={images[shown]?.url} alt={name} className="w-full rounded-4xl" />
      {images.length > 1 && (
        <div className="flex flex-wrap gap-2">
          {images.map((image, i) => (
            <button
              key={image.id}
              type="button"
              aria-label={`Show image ${i + 1}`}
              aria-pressed={i === shown}
              onClick={() => setShown(i)}
              className="rounded-2xl ring-offset-2 ring-offset-background outline-none focus-visible:ring-3 focus-visible:ring-ring/30 aria-pressed:ring-2 aria-pressed:ring-brand"
            >
              <Picture src={image.url} className="size-16" />
            </button>
          ))}
        </div>
      )}
    </div>
  )
}
