import { useMutation, useQueryClient } from '@tanstack/react-query'
import { CreditCardIcon, LoaderCircleIcon } from 'lucide-react'
import { ErrorAlert } from '@/components/page'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardHeader } from '@/components/ui/card'
import { sendJson } from '../api'
import { errorMessage } from '../lib/forms'
import { leaveTo } from '../lib/leave'
import { formatPrice } from '../lib/price'
import { useSession } from '../session'
import { checkoutQuery } from './queries'
import type { Checkout, RefundCause } from './types'

/** Sends the Buyer to the payment provider, and says how the last Payment Attempt went (009). */
export function Pay({ checkout }: { checkout: Checkout }) {
  const { token } = useSession()
  const queryClient = useQueryClient()
  const start = useMutation({
    mutationFn: () => sendJson<{ redirectUrl: string }>(`/api/checkouts/${checkout.id}/payment-attempts`, { token }),
    onSuccess: ({ redirectUrl }) => leaveTo(redirectUrl),
    // It may be Paid or Expired by now.
    onError: () => queryClient.invalidateQueries({ queryKey: checkoutQuery(checkout.id, token).queryKey }),
  })
  const last = checkout.attempts.at(-1)?.status
  const waiting = last === 'InProgress'

  return (
    <div className="flex flex-col gap-3">
      {start.error && <ErrorAlert>{errorMessage(start.error)}</ErrorAlert>}
      {last === 'Failed' && !start.error && <ErrorAlert>The last payment didn't go through. You can try again while there is time left.</ErrorAlert>}
      {waiting && (
        <p role="status" className="flex gap-2 text-sm text-muted-foreground">
          <LoaderCircleIcon className="mt-0.5 size-4 shrink-0 animate-spin" />
          Waiting for the payment provider to confirm. This page updates by itself.
        </p>
      )}
      {/* Stays disabled after a success: the browser is on its way to the provider. */}
      <Button size="lg" variant={waiting ? 'outline' : 'default'} disabled={start.isPending || start.isSuccess} onClick={() => start.mutate()}>
        <CreditCardIcon /> {waiting ? 'Start the payment again' : `Pay ${formatPrice(checkout.total)}`}
      </Button>
    </div>
  )
}

export const refundCauses: Record<RefundCause, string> = {
  CheckoutExpired: 'The payment arrived after the payment window had closed.',
  AlreadyPaid: 'The Checkout was already Paid by another payment.',
  WrongAmount: "The payment wasn't for the exact total.",
}

/** Money on its way back to the Buyer, or already there. */
export function Refunds({ refunds }: { refunds: Checkout['refunds'] }) {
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
