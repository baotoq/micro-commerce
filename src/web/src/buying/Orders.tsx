import { useEffect, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { ReceiptTextIcon } from 'lucide-react'
import { Link, useParams } from 'react-router'
import { EmptyState, ErrorAlert, Loading, Pager } from '@/components/page'
import { Badge } from '@/components/ui/badge'
import { Card, CardContent, CardHeader } from '@/components/ui/card'
import { ApiError } from '../api'
import { errorMessage } from '../lib/forms'
import { formatPrice } from '../lib/price'
import { useSession } from '../session'
import { Totals } from './CartPage'
import { timeLeft } from './countdown'
import { Pay, Refunds } from './Payment'
import { orderQuery, ordersQuery, paymentQuery } from './queries'
import { statusText, type DeliveryAddress, type OrderStatus } from './types'

/** The signed-in Buyer's Orders, newest first. */
export function OrderList() {
  const { token } = useSession()
  const [page, setPage] = useState(1)
  const { data: result, error } = useQuery(ordersQuery(page, token))

  if (!token) return <EmptyState icon={<ReceiptTextIcon />}>Sign in to see your Orders.</EmptyState>
  if (!result) return error ? <ErrorAlert>{errorMessage(error)}</ErrorAlert> : <Loading />

  return (
    <section className="flex flex-col gap-6">
      <h2 className="text-2xl font-semibold tracking-tight">Orders</h2>
      {result.totalCount === 0 ? (
        <EmptyState icon={<ReceiptTextIcon />}>You haven't placed an Order yet.</EmptyState>
      ) : (
        <>
          <Card className="py-2">
            <ul className="divide-y">
              {result.items.map((o) => (
                <li key={o.id} className="flex flex-wrap items-center gap-x-4 gap-y-1 px-6 py-4 text-sm">
                  <Link to={`/orders/${o.id}`} className="font-medium underline-offset-4 hover:underline">
                    {new Date(o.placedAt).toLocaleString()}
                  </Link>
                  <StatusBadge status={o.status} />
                  {o.status === 'AwaitingPayment' && <TimeLeft expiresAt={o.expiresAt} />}
                  <span className="ml-auto font-semibold tabular-nums">{formatPrice(o.total)}</span>
                </li>
              ))}
            </ul>
          </Card>
          <Pager page={page} result={result} onChange={setPage} />
        </>
      )}
    </section>
  )
}

const statusVariants = { AwaitingPayment: 'default', Paid: 'secondary', Delivered: 'secondary', Cancelled: 'outline' } as const

export function StatusBadge({ status }: Readonly<{ status: OrderStatus }>) {
  return <Badge variant={statusVariants[status]}>{statusText[status]}</Badge>
}

function TimeLeft({ expiresAt }: Readonly<{ expiresAt: string }>) {
  const [now, setNow] = useState(() => Date.now())
  useEffect(() => {
    const timer = setInterval(() => setNow(Date.now()), 1000)
    return () => clearInterval(timer)
  }, [])
  const left = timeLeft(expiresAt, now)
  return <span className="text-muted-foreground tabular-nums">{left ? `${left} left to pay` : 'cancelling…'}</span>
}

/** One Order: counts down its payment window, and shows its Payment and Refunds. */
export function OrderPage() {
  const id = useParams().id!
  const { token } = useSession()
  const { data: order, error } = useQuery(orderQuery(id, token))
  const { data: payment } = useQuery(paymentQuery(id, token, order?.status))
  const [now, setNow] = useState(() => Date.now())
  const waiting = order?.status === 'AwaitingPayment'
  const left = order && waiting ? timeLeft(order.expiresAt, now) : null
  const overdue = waiting && left === null

  useEffect(() => {
    if (!waiting) return
    const timer = setInterval(() => setNow(Date.now()), 1000)
    return () => clearInterval(timer)
  }, [waiting])

  if (!token) return <EmptyState icon={<ReceiptTextIcon />}>Sign in to see this Order.</EmptyState>
  if (error instanceof ApiError && error.status === 404) return <EmptyState icon={<ReceiptTextIcon />}>Order not found.</EmptyState>
  if (!order) return error ? <ErrorAlert>{errorMessage(error)}</ErrorAlert> : <Loading />

  return (
    <section className="flex flex-col gap-6">
      <header className="flex flex-col gap-2">
        <h2 className="text-2xl font-semibold tracking-tight">Order</h2>
        <p className="flex flex-wrap items-center gap-2 text-sm text-muted-foreground tabular-nums">
          <StatusBadge status={order.status} />
          {left && `time left to pay: ${left}`}
          {overdue && 'cancelling…'}
        </p>
        {order.deliveredAt && <p className="text-sm text-muted-foreground">Delivered on {new Date(order.deliveredAt).toLocaleString()}.</p>}
        {waiting && <p className="text-sm text-muted-foreground">Your stock is held until then.</p>}
        {order.paidAt && (
          <p className="text-sm text-muted-foreground">Thank you. Your payment arrived on {new Date(order.paidAt).toLocaleString()}.</p>
        )}
        {order.status === 'Cancelled' && (
          <p className="text-sm text-muted-foreground">
            It wasn't paid in time, so its stock was released.{' '}
            <Link to="/" className="underline underline-offset-4">
              Browse Products
            </Link>
            {payment &&
              payment.attempts.length > 0 &&
              payment.refunds.length === 0 &&
              ' If a payment still arrives, it is refunded in full.'}
          </p>
        )}
      </header>
      <div className="grid items-start gap-6 lg:grid-cols-[1fr_20rem]">
        <div className="flex flex-col gap-6">
          <Card>
            <CardHeader>
              <h3 className="font-medium">Items</h3>
            </CardHeader>
            <CardContent>
              <LineSummary lines={order.lines.map((line) => ({ ...line, total: line.unitPrice * line.quantity }))} />
            </CardContent>
          </Card>
          <Refunds refunds={payment?.refunds ?? []} />
        </div>
        <Card>
          <CardContent className="flex flex-col gap-6">
            <Totals items={order.itemsTotal} shipping={order.shippingFee} total={order.total} />
            {left && <Pay order={order} />}
            <div>
              <h3 className="mb-1 font-medium">Delivery Address</h3>
              <Address address={order.deliveryAddress} />
            </div>
          </CardContent>
        </Card>
      </div>
    </section>
  )
}

export function Address({ address }: Readonly<{ address: DeliveryAddress }>) {
  return (
    <address className="text-muted-foreground not-italic">
      {address.recipientName}, {address.phone}
      <br />
      {address.street}, {address.ward}, {address.province}
    </address>
  )
}

/** What is being bought, one line per Product. */
export function LineSummary({
  lines,
}: Readonly<{
  lines: { productId: string; quantity: number; productName: string | null; total: number | null }[]
}>) {
  return (
    <ul className="flex flex-col gap-2">
      {lines.map((line) => (
        <li key={line.productId} className="flex justify-between gap-4">
          <span>
            {line.quantity} × {line.productName ?? 'Unavailable Product'}
          </span>
          {line.total !== null && <span className="tabular-nums">{formatPrice(line.total)}</span>}
        </li>
      ))}
    </ul>
  )
}
