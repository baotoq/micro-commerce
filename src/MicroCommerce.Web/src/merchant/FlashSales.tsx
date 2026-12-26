import { useCallback, useEffect, useState, type FormEvent } from 'react'
import { Link } from 'react-router'
import { getJson, sendJson } from '../api'
import { errorMessage, Field, fieldErrors } from '../lib/forms'
import { formatPrice } from '../lib/price'
import { useSession } from '../session'
import type { MerchantProduct, MerchantProductSummary, Page } from './products'

type FlashSale = {
  id: string
  status: 'Scheduled' | 'Running' | 'Ended'
  startsAt: string
  endsAt: string
  limitPerAccount: number | null
  offers: { variantId: string; productId: string | null; productName: string | null; optionValues: string[]; price: number; units: number; sold: number }[]
}

/** The Merchant's own Flash Sales, and a form to schedule one (022). */
export function FlashSales() {
  const { token } = useSession()
  const [sales, setSales] = useState<Page<FlashSale> | null>(null)
  const [error, setError] = useState<unknown>(null)

  const load = useCallback(() => {
    if (token) getJson<Page<FlashSale>>('/api/merchant/flash-sales?pageSize=50', token).then(setSales, setError)
  }, [token])
  useEffect(load, [load])

  return (
    <section>
      <h3>Flash Sales</h3>
      <ScheduleForm onScheduled={load} />
      {error !== null && <p role="alert">{errorMessage(error)}</p>}
      {sales?.items.length === 0 && <p>You have no Flash Sales yet.</p>}
      <ul>
        {sales?.items.map((sale) => (
          <li key={sale.id}>
            <strong>{sale.status}</strong> · {new Date(sale.startsAt).toLocaleString()} to {new Date(sale.endsAt).toLocaleString()}
            {sale.limitPerAccount && ` · at most ${sale.limitPerAccount} per Account`}
            <ul>
              {sale.offers.map((o) => (
                <li key={o.variantId}>
                  {o.productId ? <Link to={`/merchant/products/${o.productId}`}>{o.productName}</Link> : 'Deleted Variant'}
                  {o.optionValues.length > 0 && ` (${o.optionValues.join(' / ')})`} · {formatPrice(o.price)} · {o.sold} of {o.units} sold
                </li>
              ))}
            </ul>
          </li>
        ))}
      </ul>
    </section>
  )
}

type Row = { price: string; units: string }

function ScheduleForm({ onScheduled }: { onScheduled: () => void }) {
  const { token } = useSession()
  const [products, setProducts] = useState<MerchantProductSummary[]>([])
  const [product, setProduct] = useState<MerchantProduct | null>(null)
  const [rows, setRows] = useState<Record<string, Row>>({})
  const [startsAt, setStartsAt] = useState('')
  const [endsAt, setEndsAt] = useState('')
  const [limit, setLimit] = useState('')
  const [error, setError] = useState<unknown>(null)
  const [busy, setBusy] = useState(false)

  useEffect(() => {
    if (!token) return
    getJson<Page<MerchantProductSummary>>('/api/merchant/products?pageSize=100', token).then(
      (p) => setProducts(p.items.filter((x) => x.status === 'Published')),
      setError,
    )
  }, [token])

  const choose = (id: string) => {
    setProduct(null)
    setRows({})
    if (id) getJson<MerchantProduct>(`/api/merchant/products/${id}`, token).then(setProduct, setError)
  }
  const setRow = (id: string, change: Partial<Row>) => setRows((r) => ({ ...r, [id]: { ...(r[id] ?? { price: '', units: '' }), ...change } }))
  // Variants without a price stay out of the Flash Sale.
  const offers = (product?.variants ?? []).filter((v) => rows[v.id]?.price)

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    setBusy(true)
    setError(null)
    try {
      await sendJson('/api/merchant/flash-sales', {
        token,
        body: {
          startsAt: startsAt ? new Date(startsAt).toISOString() : new Date().toISOString(),
          endsAt: new Date(endsAt).toISOString(),
          limitPerAccount: limit ? Number(limit) : null,
          offers: offers.map((v) => ({ variantId: v.id, price: Number(rows[v.id]!.price), units: Number(rows[v.id]!.units) })),
        },
      })
      setProduct(null)
      setRows({})
      onScheduled()
    } catch (e) {
      setError(e)
    }
    setBusy(false)
  }

  const errors = fieldErrors(error)
  return (
    <form onSubmit={(e) => void submit(e)}>
      <fieldset disabled={busy}>
        <legend>Schedule a Flash Sale</legend>
        {error !== null && <p role="alert">{errors['offers']?.join(' ') ?? errorMessage(error)}</p>}
        <Field label="Product" field="product" errors={errors}>
          <select value={product?.id ?? ''} onChange={(e) => choose(e.target.value)} required>
            <option value="">Choose a Published Product…</option>
            {products.map((p) => (
              <option key={p.id} value={p.id}>
                {p.name}
              </option>
            ))}
          </select>
        </Field>
        <Field label="Starts (empty: now)" field="startsAt" errors={errors}>
          <input type="datetime-local" value={startsAt} onChange={(e) => setStartsAt(e.target.value)} />
        </Field>
        <Field label="Ends" field="endsAt" errors={errors}>
          <input type="datetime-local" value={endsAt} onChange={(e) => setEndsAt(e.target.value)} required />
        </Field>
        <Field label="Limit per Account (empty: none)" field="limitPerAccount" errors={errors}>
          <input type="number" min={1} value={limit} onChange={(e) => setLimit(e.target.value)} />
        </Field>
        {product && (
          <table>
            <thead>
              <tr>
                <th>Variant</th>
                <th>Normal price</th>
                <th>Flash Sale price</th>
                <th>Units</th>
              </tr>
            </thead>
            <tbody>
              {product.variants.map((v) => {
                const name = v.optionValues.join(' / ') || 'Default'
                return (
                  <tr key={v.id}>
                    <td>{name}</td>
                    <td>{formatPrice(v.price)}</td>
                    <td>
                      <input type="number" min={1} max={v.price - 1} aria-label={`${name} Flash Sale price`} value={rows[v.id]?.price ?? ''} onChange={(e) => setRow(v.id, { price: e.target.value })} />
                    </td>
                    <td>
                      <input type="number" min={1} aria-label={`${name} units`} required={Boolean(rows[v.id]?.price)} value={rows[v.id]?.units ?? ''} onChange={(e) => setRow(v.id, { units: e.target.value })} />
                    </td>
                  </tr>
                )
              })}
            </tbody>
          </table>
        )}
        <button type="submit" disabled={offers.length === 0}>
          Schedule Flash Sale
        </button>
      </fieldset>
    </form>
  )
}
