import { useState, type SubmitEvent } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { toast } from 'sonner'
import { ErrorAlert, Loading } from '@/components/page'
import { Button } from '@/components/ui/button'
import { Card, CardContent } from '@/components/ui/card'
import { FieldSet } from '@/components/ui/field'
import { Input } from '@/components/ui/input'
import { sendJson } from '../api'
import { conflictMessage, errorMessage, Field } from '../lib/forms'
import { useSession } from '../session'
import { stockFormQuery } from './queries'
import { conflictMessages, type Stock } from './types'

/** How many units are on hand. Inventory keeps it, so it is saved apart from the Product's details. */
export function StockForm({ productId }: Readonly<{ productId: string }>) {
  const { token } = useSession()
  const { data: stock, error } = useQuery(stockFormQuery(productId, token))

  if (!stock) return error ? <ErrorAlert>{errorMessage(error)}</ErrorAlert> : <Loading />
  return <StockEditor stock={stock} />
}

function StockEditor({ stock }: Readonly<{ stock: Stock }>) {
  const { token } = useSession()
  const queryClient = useQueryClient()
  const [units, setUnits] = useState(String(stock.stock))
  const save = useMutation({
    mutationFn: () =>
      sendJson<Stock>(`/api/inventory/admin/stock/${stock.productId}`, {
        token,
        method: 'PUT',
        body: { stock: Number(units), version: stock.version },
      }),
    onSuccess: (saved) => {
      queryClient.setQueryData(stockFormQuery(saved.productId, token).queryKey, saved)
      toast.success('Stock updated.')
    },
  })

  const submit = (e: SubmitEvent) => {
    e.preventDefault()
    save.mutate()
  }

  return (
    <Card>
      <CardContent>
        <form onSubmit={submit}>
          <FieldSet disabled={save.isPending} className="min-w-0 gap-4">
            {save.error && <ErrorAlert>{conflictMessage(save.error, conflictMessages)}</ErrorAlert>}
            <Field label="Stock" field="stock" errors={{}}>
              <Input type="number" min={0} value={units} onChange={(e) => setUnits(e.target.value)} required />
            </Field>
            {stock.reserved > 0 && <p className="text-sm text-muted-foreground">Unpaid Orders hold {stock.reserved} of the stock.</p>}
            <Button type="submit" variant="outline" className="self-start">
              Update stock
            </Button>
          </FieldSet>
        </form>
      </CardContent>
    </Card>
  )
}
