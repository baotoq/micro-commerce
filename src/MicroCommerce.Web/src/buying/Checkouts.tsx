import { useEffect, useState } from 'react'
import { ReceiptTextIcon } from 'lucide-react'
import { Link, useParams } from 'react-router'
import { EmptyState, ErrorAlert, Loading } from '@/components/page'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardHeader } from '@/components/ui/card'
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

  if (!token) return <EmptyState icon={<ReceiptTextIcon />}>Sign in to see your Checkouts.</EmptyState>
  if (error) return <ErrorAlert>{error}</ErrorAlert>
  if (!result) return <Loading />

  return (
    <section className="flex flex-col gap-6">
      <h2 className="text-2xl font-semibold tracking-tight">Checkouts</h2>
      {result.totalCount === 0 ? (
        <EmptyState icon={<ReceiptTextIcon />}>You haven't placed a Checkout yet.</EmptyState>
      ) : (
        <>
          <ul className="divide-y rounded-xl border">
            {result.items.map((c) => (
              <li key={c.id} className="flex flex-wrap items-center gap-x-4 gap-y-1 px-4 py-3 text-sm">
                <Link to={`/checkouts/${c.id}`} className="font-medium underline-offset-4 hover:underline">
                  {new Date(c.placedAt).toLocaleString()}
                </Link>
                <StatusBadge status={c.status} />
                {c.status === 'AwaitingPayment' && <TimeLeft expiresAt={c.expiresAt} />}
                <span className="ml-auto font-semibold tabular-nums">{formatPrice(c.total)}</span>
              </li>
            ))}
          </ul>
          <nav className="flex justify-center gap-2">
            <Button variant="outline" disabled={page === 1} onClick={() => setPage(page - 1)}>
              Newer
            </Button>
            <Button variant="outline" disabled={page * result.pageSize >= result.totalCount} onClick={() => setPage(page + 1)}>
              Older
            </Button>
          </nav>
        </>
      )}
    </section>
  )
}

function StatusBadge({ status }: { status: Checkout['status'] }) {
  return <Badge variant={status === 'AwaitingPayment' ? 'default' : 'secondary'}>{statusText[status]}</Badge>
}

function TimeLeft({ expiresAt }: { expiresAt: string }) {
  const [now, setNow] = useState(() => Date.now())
  useEffect(() => {
    const timer = setInterval(() => setNow(Date.now()), 1000)
    return () => clearInterval(timer)
  }, [])
  const left = timeLeft(expiresAt, now)
  return <span className="text-muted-foreground tabular-nums">{left ? `${left} left to pay` : 'expiring…'}</span>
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

  if (!token) return <EmptyState icon={<ReceiptTextIcon />}>Sign in to see this Checkout.</EmptyState>
  if (error instanceof ApiError && error.status === 404) return <EmptyState icon={<ReceiptTextIcon />}>Checkout not found.</EmptyState>
  if (error) return <ErrorAlert>{errorMessage(error)}</ErrorAlert>
  if (!checkout) return <Loading />

  const address = checkout.deliveryAddress
  return (
    <section className="flex flex-col gap-6">
      <header className="flex flex-col gap-2">
        <h2 className="text-2xl font-semibold tracking-tight">Checkout</h2>
        <p className="flex flex-wrap items-center gap-2 text-sm text-muted-foreground tabular-nums">
          <StatusBadge status={checkout.status} />
          {left && `expires in ${left}`}
          {overdue && 'expiring…'}
        </p>
        {waiting && <p className="text-sm text-muted-foreground">Your stock is held until then. Paying isn't available yet.</p>}
        {checkout.status === 'Expired' && (
          <p className="text-sm text-muted-foreground">
            It wasn't paid in time, so its stock was released.{' '}
            <Link to="/" className="underline underline-offset-4">
              Browse Products
            </Link>
          </p>
        )}
      </header>
      <div className="grid items-start gap-6 lg:grid-cols-[1fr_20rem]">
        <div className="flex flex-col gap-6">
          {checkout.merchants.map((m) => (
            <Card key={m.merchantId}>
              <CardHeader>
                <h3 className="font-medium">
                  <Link to={`/shops/${m.merchantId}`} className="underline-offset-4 hover:underline">
                    {m.shopName}
                  </Link>
                </h3>
              </CardHeader>
              <CardContent className="flex flex-col gap-3">
                <LineSummary lines={m.lines.map((line) => ({ ...line, total: line.unitPrice * line.quantity }))} />
                <p className="border-t pt-3 text-muted-foreground">Shipping Fee: {formatPrice(m.shippingFee)}</p>
              </CardContent>
            </Card>
          ))}
        </div>
        <Card>
          <CardContent className="flex flex-col gap-6">
            <Totals items={checkout.itemsTotal} shipping={checkout.shippingTotal} total={checkout.total} />
            <div>
              <h3 className="mb-1 font-medium">Delivery Address</h3>
              <address className="text-muted-foreground not-italic">
                {address.recipientName}, {address.phone}
                <br />
                {address.street}, {address.ward}, {address.province}
              </address>
            </div>
          </CardContent>
        </Card>
      </div>
    </section>
  )
}

/** What is being bought, one line per Variant. */
export function LineSummary({
  lines,
}: {
  lines: { variantId: string; quantity: number; productName: string | null; optionValues: string[]; total: number | null }[]
}) {
  return (
    <ul className="flex flex-col gap-2">
      {lines.map((line) => (
        <li key={line.variantId} className="flex justify-between gap-4">
          <span>
            {line.quantity} × {line.productName ?? 'Unavailable Product'}
            {line.optionValues.length > 0 && <span className="text-muted-foreground"> ({line.optionValues.join(' / ')})</span>}
          </span>
          {line.total !== null && <span className="tabular-nums">{formatPrice(line.total)}</span>}
        </li>
      ))}
    </ul>
  )
}
