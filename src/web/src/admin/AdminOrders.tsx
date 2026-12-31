import { useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { ReceiptTextIcon, TruckIcon } from 'lucide-react'
import { toast } from 'sonner'
import { ConfirmButton } from '@/components/confirm'
import { EmptyState, ErrorAlert, Loading, Pager } from '@/components/page'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardHeader } from '@/components/ui/card'
import { NativeSelect, NativeSelectOption } from '@/components/ui/native-select'
import { sendJson } from '../api'
import { Address, LineSummary, StatusBadge } from '../buying/Orders'
import { orderStatuses, statusText, type Order } from '../buying/types'
import { errorMessage } from '../lib/forms'
import { formatPrice } from '../lib/price'
import { useSession } from '../session'
import { adminOrdersQuery } from './queries'

/** Every Buyer's Orders, newest first. An Admin sends out the Paid ones and marks them as Delivered. */
export function AdminOrders() {
  const { token } = useSession()
  const [status, setStatus] = useState('')
  const [page, setPage] = useState(1)
  const { data: result, error } = useQuery(adminOrdersQuery(status, page, token))

  return (
    <section className="flex flex-col gap-4">
      <header className="flex flex-wrap items-center justify-between gap-2">
        <h3 className="text-lg font-semibold tracking-tight">Orders</h3>
        <NativeSelect
          aria-label="Status"
          value={status}
          onChange={(e) => {
            setStatus(e.target.value)
            setPage(1)
          }}
        >
          <NativeSelectOption value="">Every status</NativeSelectOption>
          {orderStatuses.map((s) => (
            <NativeSelectOption key={s} value={s}>
              {statusText[s]}
            </NativeSelectOption>
          ))}
        </NativeSelect>
      </header>
      {error && <ErrorAlert>{errorMessage(error)}</ErrorAlert>}
      {!result && !error && <Loading />}
      {result?.totalCount === 0 && <EmptyState icon={<ReceiptTextIcon />}>No Orders here.</EmptyState>}
      {result && result.totalCount > 0 && (
        <>
          <ul className="flex flex-col gap-4">
            {result.items.map((order) => (
              <li key={order.id}>
                <OrderCard order={order} />
              </li>
            ))}
          </ul>
          <Pager page={page} result={result} onChange={setPage} />
        </>
      )}
    </section>
  )
}

function OrderCard({ order }: Readonly<{ order: Order }>) {
  const { token } = useSession()
  const queryClient = useQueryClient()
  const deliver = useMutation({
    mutationFn: () => sendJson<Order>(`/api/checkout/admin/orders/${order.id}/deliver`, { token }),
    onSuccess: () => toast.success('Marked as delivered.'),
    // Also when it was refused: the Order may have changed elsewhere.
    onSettled: () => queryClient.invalidateQueries({ queryKey: ['admin', 'orders'] }),
  })

  return (
    <Card>
      <CardHeader className="flex flex-wrap items-center gap-x-4 gap-y-1">
        <h4 className="font-medium">{new Date(order.placedAt).toLocaleString()}</h4>
        <StatusBadge status={order.status} />
        <span className="font-mono text-xs text-muted-foreground">{order.id}</span>
        <span className="ml-auto font-semibold tabular-nums">{formatPrice(order.total)}</span>
      </CardHeader>
      <CardContent className="flex flex-col gap-4">
        <div className="grid gap-4 sm:grid-cols-2">
          <LineSummary lines={order.lines.map((line) => ({ ...line, total: line.unitPrice * line.quantity }))} />
          <Address address={order.deliveryAddress} />
        </div>
        {deliver.error && <ErrorAlert>{errorMessage(deliver.error)}</ErrorAlert>}
        {order.status === 'Paid' && (
          <ConfirmButton
            trigger={<Button className="self-start" disabled={deliver.isPending} />}
            title="Mark this Order as delivered?"
            description="The Buyer gets a Notification. This can’t be undone."
            action="Mark as delivered"
            actionVariant="default"
            onConfirm={() => deliver.mutate()}
          >
            <TruckIcon /> Mark as delivered
          </ConfirmButton>
        )}
        {order.deliveredAt && <p className="text-sm text-muted-foreground">Delivered on {new Date(order.deliveredAt).toLocaleString()}</p>}
      </CardContent>
    </Card>
  )
}
