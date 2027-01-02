import type { ReactNode } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { CreditCardIcon, LoaderCircleIcon } from 'lucide-react'
import { ErrorAlert } from '@/components/page'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardHeader } from '@/components/ui/card'
import { sendJson } from '../api'
import { errorMessage } from '../lib/forms'
import { leaveTo } from '../lib/leave'
import { formatPrice } from '../lib/price'
import { useSession } from '../session'
import { orderQuery, paymentQuery } from './queries'
import type { Order, Payment, RefundCause } from './types'

/** Sends the Buyer to the payment provider, and says how the last Payment Attempt went (043). */
export function Pay({ order }: Readonly<{ order: Order }>) {
  const { token } = useSession()
  const queryClient = useQueryClient()
  const { data: payment } = useQuery(paymentQuery(order.id, token, order.status))
  const start = useMutation({
    mutationFn: () => sendJson<{ redirectUrl: string }>(`/api/payment/payments/${order.id}/attempts`, { token }),
    onSuccess: ({ redirectUrl }) => leaveTo(redirectUrl),
    // It may be paid or closed by now.
    onError: () =>
      Promise.all(
        [orderQuery(order.id, token), paymentQuery(order.id, token)].map(({ queryKey }) => queryClient.invalidateQueries({ queryKey })),
      ),
  })
  const last = payment?.attempts.at(-1)?.status
  const waiting = last === 'InProgress'

  if (payment?.paidAt) return <Paid orderId={order.id} />

  return (
    <div className="flex flex-col gap-3">
      {start.error && <ErrorAlert>{errorMessage(start.error)}</ErrorAlert>}
      {last === 'Failed' && !start.error && (
        <ErrorAlert>The last payment didn't go through. You can try again while there is time left.</ErrorAlert>
      )}
      {waiting && <InProgress>Waiting for the payment provider to confirm. This page updates by itself.</InProgress>}
      {payment === null && <InProgress>Getting the payment ready.</InProgress>}
      {/* Stays disabled after a success: the browser is on its way to the provider. */}
      <Button
        size="lg"
        variant={waiting ? 'outline' : 'default'}
        disabled={payment === null || start.isPending || start.isSuccess}
        onClick={() => start.mutate()}
      >
        <CreditCardIcon /> {waiting ? 'Start the payment again' : `Pay ${formatPrice(order.total)}`}
      </Button>
    </div>
  )
}

/** Payment has the money, and the Order learns of it a moment later. */
function Paid({ orderId }: Readonly<{ orderId: string }>) {
  const { token } = useSession()
  useQuery({ ...orderQuery(orderId, token), refetchInterval: 1000 })
  return <InProgress>Your payment arrived. The Order is being updated.</InProgress>
}

function InProgress({ children }: Readonly<{ children: ReactNode }>) {
  return (
    <p role="status" className="flex gap-2 text-sm text-muted-foreground">
      <LoaderCircleIcon className="mt-0.5 size-4 shrink-0 animate-spin" />
      {children}
    </p>
  )
}

export const refundCauses: Record<RefundCause, string> = {
  TooLate: 'The payment arrived after its time was up.',
  OrderCancelled: 'The Order was cancelled.',
  AlreadyPaid: 'The Order was already Paid by another payment.',
  WrongAmount: "The payment wasn't for the exact total.",
}

/** Money on its way back to the Buyer, or already there. */
export function Refunds({ refunds }: Readonly<{ refunds: Payment['refunds'] }>) {
  if (refunds.length === 0) return null
  return (
    <Card>
      <CardHeader>
        <h3 className="font-medium">Refunds</h3>
      </CardHeader>
      <CardContent>
        <ul className="flex flex-col gap-3">
          {refunds.map((r) => (
            <li key={r.id} className="flex justify-between gap-4">
              <span>
                {r.completedAt ? `Refunded on ${new Date(r.completedAt).toLocaleString()}` : 'Refund in progress'}
                <span className="block text-muted-foreground">{refundCauses[r.cause]}</span>
              </span>
              <span className="font-medium tabular-nums">{formatPrice(r.amount)}</span>
            </li>
          ))}
        </ul>
      </CardContent>
    </Card>
  )
}
