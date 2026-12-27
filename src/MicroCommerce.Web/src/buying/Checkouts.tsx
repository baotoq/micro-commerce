import { useEffect, useState } from 'react'
import { Link, useParams } from 'react-router'
import { ApiError, getJson } from '../api'
import { errorMessage } from '../lib/forms'
import { formatPrice } from '../lib/price'
import type { Page } from '../marketplace/types'
import { useSession } from '../session'
import { Totals } from './CartPage'
import { timeLeft } from './countdown'
import type { Checkout } from './types'

const statusText = { AwaitingPayment: 'Awaiting Payment', Expired: 'Expired' } as const

/** The signed-in Buyer's Checkouts, newest first. */
export function CheckoutList() {
  const { token } = useSession()
  const [page, setPage] = useState(1)
  const [result, setResult] = useState<Page<Checkout> | null>(null)
  const [error, setError] = useState<string | null>(null)

  useEffect(() => {
    if (!token) return
    let cancelled = false
    getJson<Page<Checkout>>(`/api/checkouts?page=${page}`, token).then(
      (r) => !cancelled && setResult(r),
      (e: unknown) => !cancelled && setError(errorMessage(e)),
    )
    return () => {
      cancelled = true
    }
  }, [token, page])

  if (!token) return <p>Sign in to see your Checkouts.</p>
  if (error) return <p role="alert">{error}</p>
  if (!result) return <p>Loading…</p>

  return (
    <section>
      <h2>Checkouts</h2>
      {result.totalCount === 0 && <p>You haven't placed a Checkout yet.</p>}
      <ul>
        {result.items.map((c) => (
          <li key={c.id}>
            <Link to={`/checkouts/${c.id}`}>{new Date(c.placedAt).toLocaleString()}</Link> · {formatPrice(c.total)} · {statusText[c.status]}
            {c.status === 'AwaitingPayment' && <TimeLeft expiresAt={c.expiresAt} />}
          </li>
        ))}
      </ul>
      <button disabled={page === 1} onClick={() => setPage(page - 1)}>
        Newer
      </button>{' '}
      <button disabled={page * result.pageSize >= result.totalCount} onClick={() => setPage(page + 1)}>
        Older
      </button>
    </section>
  )
}

function TimeLeft({ expiresAt }: { expiresAt: string }) {
  const [now, setNow] = useState(() => Date.now())
  useEffect(() => {
    const timer = setInterval(() => setNow(Date.now()), 1000)
    return () => clearInterval(timer)
  }, [])
  const left = timeLeft(expiresAt, now)
  return <> · {left ? `${left} left to pay` : 'expiring…'}</>
}

/** One Checkout, counting down its payment window (008). */
export function CheckoutPage() {
  const { id } = useParams()
  const { token } = useSession()
  const [checkout, setCheckout] = useState<Checkout | null>(null)
  const [error, setError] = useState<unknown>(null)
  const [now, setNow] = useState(() => Date.now())
  const waiting = checkout?.status === 'AwaitingPayment'
  const left = checkout && waiting ? timeLeft(checkout.expiresAt, now) : null
  const overdue = waiting && left === null

  // Loads once, then again every 2 seconds between the deadline and the server's expiry.
  useEffect(() => {
    if (!token) return
    let cancelled = false
    const load = () =>
      getJson<Checkout>(`/api/checkouts/${id}`, token).then(
        (c) => !cancelled && setCheckout(c),
        (e: unknown) => !cancelled && setError(e),
      )
    void load()
    const timer = overdue ? setInterval(() => void load(), 2000) : undefined
    return () => {
      cancelled = true
      clearInterval(timer)
    }
  }, [id, token, overdue])

  useEffect(() => {
    if (!waiting) return
    const timer = setInterval(() => setNow(Date.now()), 1000)
    return () => clearInterval(timer)
  }, [waiting])

  if (!token) return <p>Sign in to see this Checkout.</p>
  if (error) return <p role="alert">{error instanceof ApiError && error.status === 404 ? 'Checkout not found.' : errorMessage(error)}</p>
  if (!checkout) return <p>Loading…</p>

  const address = checkout.deliveryAddress
  return (
    <section>
      <h2>Checkout</h2>
      <p>
        <strong>{statusText[checkout.status]}</strong>
        {left && ` · expires in ${left}`}
        {overdue && ' · expiring…'}
      </p>
      {waiting && <p>Your stock is held until then. Paying isn't available yet.</p>}
      {checkout.status === 'Expired' && (
        <p>
          It wasn't paid in time, so its stock was released. <Link to="/">Browse Products</Link>
        </p>
      )}
      {checkout.merchants.map((m) => (
        <section key={m.merchantId}>
          <h3>
            <Link to={`/shops/${m.merchantId}`}>{m.shopName}</Link>
          </h3>
          <ul>
            {m.lines.map((line) => (
              <li key={line.variantId}>
                {line.quantity} × {line.productName}
                {line.optionValues.length > 0 && ` (${line.optionValues.join(' / ')})`} · {formatPrice(line.unitPrice * line.quantity)}
              </li>
            ))}
          </ul>
          <p>Shipping Fee: {formatPrice(m.shippingFee)}</p>
        </section>
      ))}
      <Totals items={checkout.itemsTotal} shipping={checkout.shippingTotal} total={checkout.total} />
      <h3>Delivery Address</h3>
      <address>
        {address.recipientName}, {address.phone}
        <br />
        {address.street}, {address.ward}, {address.province}
      </address>
    </section>
  )
}
