import { useState } from 'react'
import { queryOptions, useMutation, useQuery } from '@tanstack/react-query'
import { FlaskConicalIcon } from 'lucide-react'
import { Link, useNavigate, useParams } from 'react-router'
import { EmptyState, ErrorAlert, Loading } from '@/components/page'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardHeader } from '@/components/ui/card'
import { FieldLegend, FieldSet } from '@/components/ui/field'
import { Input } from '@/components/ui/input'
import { ApiError, getJson, sendJson } from '../api'
import { Field, errorMessage, fieldErrors } from '../lib/forms'
import { formatPrice } from '../lib/price'

type SimulatedPayment = { attemptId: string; amount: number; returnPath: string; status: 'Open' | 'Approved' | 'Declined' | 'Closed' }

const simulatedPaymentQuery = (id: string) =>
  queryOptions({
    queryKey: ['simulated-payment', id],
    queryFn: () => getJson<SimulatedPayment>(`/api/payment/simulated-provider/payments/${id}`),
  })

/**
 * The page of the simulated payment provider, which exists in development and tests only (009 FR-013). It stands
 * in for another company's website, so it knows nothing about the Order but the amount and the way back.
 */
export function SimulatedProvider() {
  const id = useParams().id!
  const navigate = useNavigate()
  const { data: payment, error } = useQuery(simulatedPaymentQuery(id))
  const [delaySeconds, setDelaySeconds] = useState(0)
  const [times, setTimes] = useState(1)
  const decide = useMutation({
    mutationFn: (approve: boolean) =>
      sendJson(`/api/payment/simulated-provider/payments/${id}/decision`, { body: { approve, delaySeconds, times } }),
    onSuccess: () => navigate(payment!.returnPath),
  })

  if (error instanceof ApiError && error.status === 404) return <EmptyState icon={<FlaskConicalIcon />}>Payment not found.</EmptyState>
  if (!payment) return error ? <ErrorAlert>{errorMessage(error)}</ErrorAlert> : <Loading />

  const errors = fieldErrors(decide.error)
  return (
    <Card className="mx-auto max-w-md">
      <CardHeader className="flex flex-col gap-2">
        <Badge variant="secondary">
          <FlaskConicalIcon /> Test only: no real money moves
        </Badge>
        <h2 className="text-xl font-semibold tracking-tight">Simulated payment provider</h2>
      </CardHeader>
      <CardContent className="flex flex-col gap-6">
        <p className="flex items-baseline justify-between border-y py-4">
          <span className="text-muted-foreground">Pay MicroCommerce</span>
          <span className="text-2xl font-semibold tabular-nums">{formatPrice(payment.amount)}</span>
        </p>
        {payment.status === 'Open' ? (
          <>
            {decide.error && <ErrorAlert>{errorMessage(decide.error)}</ErrorAlert>}
            <FieldSet>
              <FieldLegend variant="label">How the result reaches the shop</FieldLegend>
              <div className="grid gap-4 sm:grid-cols-2">
                <Field label="Delay in seconds" field="delaySeconds" errors={errors}>
                  <Input
                    type="number"
                    min={0}
                    max={3600}
                    value={delaySeconds}
                    onChange={(e) => setDelaySeconds(e.target.valueAsNumber || 0)}
                  />
                </Field>
                <Field label="Times sent" field="times" errors={errors}>
                  <Input type="number" min={1} max={10} value={times} onChange={(e) => setTimes(e.target.valueAsNumber || 1)} />
                </Field>
              </div>
            </FieldSet>
            <div className="grid grid-cols-2 gap-3">
              <Button size="lg" variant="outline" disabled={decide.isPending} onClick={() => decide.mutate(false)}>
                Decline
              </Button>
              <Button size="lg" disabled={decide.isPending} onClick={() => decide.mutate(true)}>
                Approve
              </Button>
            </div>
          </>
        ) : (
          <p role="status">
            {payment.status === 'Closed'
              ? 'This payment was closed, because nobody decided in time.'
              : `This payment was already ${payment.status.toLowerCase()}.`}
          </p>
        )}
        <Link to={payment.returnPath} className="self-center text-sm text-muted-foreground underline underline-offset-4">
          Return to MicroCommerce
        </Link>
      </CardContent>
    </Card>
  )
}
