import { useEffect, useRef, useState } from 'react'
import { cn } from 'cn'
import { PackageXIcon } from 'lucide-react'
import { useAuth } from 'react-oidc-context'
import { Link, useLocation, useParams } from 'react-router'
import { EmptyState, ErrorAlert, Loading } from '@/components/page'
import { Picture } from '@/components/picture'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { ToggleGroup, ToggleGroupItem } from '@/components/ui/toggle-group'
import { ApiError, getJson } from '../api'
import { AddToCart } from '../buying/AddToCart'
import { errorMessage } from '../lib/forms'
import { formatPrice } from '../lib/price'
import { recordProductView, type FromSearch } from '../lib/traffic'
import { useSession } from '../session'
import { FlashSale } from './FlashSale'
import { useLiveOffers } from './liveOffers'
import type { ProductDetail } from './types'

/** A Published Product: images, details, and each Variant's price and Availability, live. */
export function ProductPage() {
  const { id } = useParams()
  const { token } = useSession()
  const { isLoading: signingIn } = useAuth()
  const searchQuery = (useLocation().state as FromSearch)?.searchQuery
  const viewed = useRef<string | null>(null)
  const [product, setProduct] = useState<ProductDetail | null>(null)
  const [error, setError] = useState<unknown>(null)
  const [selected, setSelected] = useState<string[]>([])
  const live = useLiveOffers(product?.id)

  useEffect(() => {
    let cancelled = false
    setProduct(null)
    setError(null)
    getJson<ProductDetail>(`/api/marketplace/products/${id}`).then(
      (p) => {
        if (cancelled) return
        setProduct(p)
        setSelected(p.options.map((o) => o.values[0] ?? ''))
      },
      (e: unknown) => !cancelled && setError(e),
    )
    return () => {
      cancelled = true
    }
  }, [id])

  // One view per opened Product. It waits for the session, so a Merchant's own visit is recognised.
  const loadedId = product?.id
  useEffect(() => {
    if (!loadedId || signingIn || viewed.current === loadedId) return
    viewed.current = loadedId
    recordProductView(loadedId, searchQuery, token)
  }, [loadedId, signingIn, searchQuery, token])

  if (error instanceof ApiError && error.status === 404) return <EmptyState icon={<PackageXIcon />}>This Product is not available.</EmptyState>
  if (error) return <ErrorAlert>{errorMessage(error)}</ErrorAlert>
  if (!product) return <Loading />

  // The Merchant may have edited the Variants since: then the live ones win, and the choice may be gone.
  const variants = live?.variants ?? product.variants
  const clockOffset = live?.clockOffset ?? 0
  const variant = variants.find((v) => v.optionValues.every((value, i) => value === selected[i]))

  return (
    <article className="grid gap-8 md:grid-cols-2 lg:gap-12">
      <Gallery key={product.id} images={product.images} name={product.name} />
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
            <span className={cn('text-3xl font-semibold tabular-nums', variant.flashSale ? 'text-sale' : 'text-foreground')}>{formatPrice(variant.price)}</span>
            {` · ${variant.availability > 0 ? `${variant.availability} available` : 'Sold out'}`}
          </p>
        )}
        {variant?.flashSale && <FlashSale sale={variant.flashSale} clockOffset={clockOffset} />}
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
                <ToggleGroupItem key={value} value={value} className="px-4 aria-pressed:border-primary aria-pressed:bg-primary/10">
                  {value}
                </ToggleGroupItem>
              ))}
            </ToggleGroup>
          </div>
        ))}
        {variant && <AddToCart key={variant.id} variantId={variant.id} availability={variant.availability} />}
        {product.description && <p className="leading-relaxed whitespace-pre-line text-muted-foreground">{product.description}</p>}
        {variants.length > 1 && (
          <Table>
            <TableHeader>
              <TableRow>
                <TableHead>Variant</TableHead>
                <TableHead className="text-right">Price</TableHead>
                <TableHead className="text-right">Availability</TableHead>
              </TableRow>
            </TableHeader>
            <TableBody>
              {variants.map((v) => (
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
      <Picture src={images[shown]?.url} alt={name} className="w-full rounded-xl" />
      {images.length > 1 && (
        <div className="flex flex-wrap gap-2">
          {images.map((image, i) => (
            <button
              key={image.id}
              type="button"
              aria-label={`Show image ${i + 1}`}
              aria-pressed={i === shown}
              onClick={() => setShown(i)}
              className="rounded-lg ring-offset-2 ring-offset-background outline-none focus-visible:ring-3 focus-visible:ring-ring/50 aria-pressed:ring-2 aria-pressed:ring-primary"
            >
              <Picture src={image.url} className="size-16" />
            </button>
          ))}
        </div>
      )}
    </div>
  )
}
