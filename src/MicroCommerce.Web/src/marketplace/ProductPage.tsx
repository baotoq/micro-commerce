import { useEffect, useRef, useState } from 'react'
import { useAuth } from 'react-oidc-context'
import { Link, useLocation, useParams } from 'react-router'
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

  if (error) return <p role="alert">{error instanceof ApiError && error.status === 404 ? 'This Product is not available.' : errorMessage(error)}</p>
  if (!product) return <p>Loading…</p>

  // The Merchant may have edited the Variants since: then the live ones win, and the choice may be gone.
  const variants = live?.variants ?? product.variants
  const clockOffset = live?.clockOffset ?? 0
  const variant = variants.find((v) => v.optionValues.every((value, i) => value === selected[i]))

  return (
    <article>
      <h2>{product.name}</h2>
      <p>
        Sold by <Link to={`/shops/${product.shop.id}`}>{product.shop.shopName}</Link> · {product.category.name}
      </p>
      {product.images.length === 0 ? (
        <div aria-label="No image" style={{ width: 320, height: 320, background: '#eee' }} />
      ) : (
        <div style={{ display: 'flex', gap: '0.5rem', overflowX: 'auto' }}>
          {product.images.map((image, i) => (
            <img key={image.id} src={image.url} alt={i === 0 ? product.name : ''} width={320} height={320} style={{ objectFit: 'cover' }} />
          ))}
        </div>
      )}
      {product.description && <p>{product.description}</p>}
      {product.options.map((option, i) => (
        <label key={option.name} style={{ display: 'block' }}>
          {option.name}{' '}
          <select value={selected[i]} onChange={(e) => setSelected(selected.map((s, j) => (j === i ? e.target.value : s)))}>
            {option.values.map((value) => (
              <option key={value}>{value}</option>
            ))}
          </select>
        </label>
      ))}
      {variant && (
        <p>
          {formatPrice(variant.price)} · {variant.availability > 0 ? `${variant.availability} available` : 'Sold out'}
        </p>
      )}
      {variant?.flashSale && <FlashSale sale={variant.flashSale} clockOffset={clockOffset} />}
      {variant && <AddToCart key={variant.id} variantId={variant.id} availability={variant.availability} />}
      {variants.length > 1 && (
        <table>
          <thead>
            <tr>
              <th>Variant</th>
              <th>Price</th>
              <th>Availability</th>
            </tr>
          </thead>
          <tbody>
            {variants.map((v) => (
              <tr key={v.id}>
                <td>{v.optionValues.join(' / ')}</td>
                <td>{formatPrice(v.price)}</td>
                <td>{v.availability > 0 ? v.availability : 'Sold out'}</td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
    </article>
  )
}
