import { useState, type FormEvent } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { cn } from 'cn'
import { ZapIcon } from 'lucide-react'
import { Link } from 'react-router'
import { toast } from 'sonner'
import { EmptyState, ErrorAlert } from '@/components/page'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Card, CardContent } from '@/components/ui/card'
import { FieldLegend, FieldSet } from '@/components/ui/field'
import { Input } from '@/components/ui/input'
import { NativeSelect, NativeSelectOption } from '@/components/ui/native-select'
import { Table, TableBody, TableCell, TableHead, TableHeader, TableRow } from '@/components/ui/table'
import { sendJson } from '../api'
import { errorMessage, Field, fieldErrors } from '../lib/forms'
import { formatPrice } from '../lib/price'
import { useSession } from '../session'
import { flashSalesQuery, merchantProductQuery, merchantProductsQuery } from './queries'

/** The Merchant's own Flash Sales, and a form to schedule one (022). */
export function FlashSales() {
  const { token } = useSession()
  const { data: sales, error } = useQuery(flashSalesQuery(token))

  return (
    <section className="flex flex-col gap-6">
      <h3 className="text-lg font-semibold tracking-tight">Flash Sales</h3>
      <ScheduleForm />
      {error && <ErrorAlert>{errorMessage(error)}</ErrorAlert>}
      {sales?.items.length === 0 && <EmptyState icon={<ZapIcon />}>You have no Flash Sales yet.</EmptyState>}
      <ul className="flex flex-col gap-3">
        {sales?.items.map((sale) => (
          <li key={sale.id} className="flex flex-col gap-3 rounded-4xl bg-card p-6 text-sm shadow-md ring-1 ring-foreground/5 dark:ring-foreground/10">
            <div className="flex flex-wrap items-center gap-x-3 gap-y-1">
              <Badge variant={sale.status === 'Scheduled' ? 'outline' : 'secondary'} className={cn(sale.status === 'Running' && 'bg-sale text-background')}>
                {sale.status}
              </Badge>
              <span>
                {new Date(sale.startsAt).toLocaleString()} to {new Date(sale.endsAt).toLocaleString()}
              </span>
              {sale.limitPerAccount && <span className="text-muted-foreground">at most {sale.limitPerAccount} per Account</span>}
            </div>
            <ul className="flex flex-col gap-1">
              {sale.offers.map((o) => (
                <li key={o.variantId} className="flex flex-wrap justify-between gap-x-4 tabular-nums">
                  <span>
                    {o.productId ? (
                      <Link to={`/merchant/products/${o.productId}`} className="font-medium underline-offset-4 hover:underline">
                        {o.productName}
                      </Link>
                    ) : (
                      'Deleted Variant'
                    )}
                    {o.optionValues.length > 0 && ` (${o.optionValues.join(' / ')})`}
                  </span>
                  <span className="text-muted-foreground">
                    {formatPrice(o.price)} · {o.sold} of {o.units} sold
                  </span>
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

function ScheduleForm() {
  const { token } = useSession()
  const queryClient = useQueryClient()
  const [productId, setProductId] = useState('')
  const [rows, setRows] = useState<Record<string, Row>>({})
  const [startsAt, setStartsAt] = useState('')
  const [endsAt, setEndsAt] = useState('')
  const [limit, setLimit] = useState('')
  const { data: products, error: productsError } = useQuery(merchantProductsQuery(token))
  const published = products?.items.filter((p) => p.status === 'Published')
  const { data: product, error: productError } = useQuery(merchantProductQuery(productId, token))
  const schedule = useMutation({
    mutationFn: (body: object) => sendJson('/api/merchant/flash-sales', { token, body }),
    onSuccess: () => {
      choose('')
      toast.success('The Flash Sale is scheduled.')
      return queryClient.invalidateQueries({ queryKey: flashSalesQuery(token).queryKey })
    },
  })

  const choose = (id: string) => {
    setProductId(id)
    setRows({})
  }
  const setRow = (id: string, change: Partial<Row>) => setRows((r) => ({ ...r, [id]: { ...(r[id] ?? { price: '', units: '' }), ...change } }))
  // Variants without a price stay out of the Flash Sale.
  const offers = (product?.variants ?? []).filter((v) => rows[v.id]?.price)

  const submit = (e: FormEvent) => {
    e.preventDefault()
    schedule.mutate({
      startsAt: startsAt ? new Date(startsAt).toISOString() : new Date().toISOString(),
      endsAt: new Date(endsAt).toISOString(),
      limitPerAccount: limit ? Number(limit) : null,
      offers: offers.map((v) => ({ variantId: v.id, price: Number(rows[v.id]!.price), units: Number(rows[v.id]!.units) })),
    })
  }

  const error = schedule.error ?? productsError ?? productError
  const errors = fieldErrors(error)
  return (
    <form onSubmit={submit}>
      <Card>
        <CardContent>
          <FieldSet disabled={schedule.isPending} className="min-w-0">
            <FieldLegend>Schedule a Flash Sale</FieldLegend>
            {error && <ErrorAlert>{errors['offers']?.join(' ') ?? errorMessage(error)}</ErrorAlert>}
            <div className="grid items-start gap-4 sm:grid-cols-2">
              <Field label="Product" field="product" errors={errors}>
                <NativeSelect className="w-full" value={productId} onChange={(e) => choose(e.target.value)} required>
                  <NativeSelectOption value="">Choose a Published Product…</NativeSelectOption>
                  {published?.map((p) => (
                    <NativeSelectOption key={p.id} value={p.id}>
                      {p.name}
                    </NativeSelectOption>
                  ))}
                </NativeSelect>
              </Field>
              <Field label="Limit per Account (empty: none)" field="limitPerAccount" errors={errors}>
                <Input type="number" min={1} value={limit} onChange={(e) => setLimit(e.target.value)} />
              </Field>
              <Field label="Starts (empty: now)" field="startsAt" errors={errors}>
                <Input type="datetime-local" value={startsAt} onChange={(e) => setStartsAt(e.target.value)} />
              </Field>
              <Field label="Ends" field="endsAt" errors={errors}>
                <Input type="datetime-local" value={endsAt} onChange={(e) => setEndsAt(e.target.value)} required />
              </Field>
            </div>
            {product && (
              <Table>
                <TableHeader>
                  <TableRow>
                    <TableHead>Variant</TableHead>
                    <TableHead>Normal price</TableHead>
                    <TableHead>Flash Sale price</TableHead>
                    <TableHead>Units</TableHead>
                  </TableRow>
                </TableHeader>
                <TableBody>
                  {product.variants.map((v) => {
                    const name = v.optionValues.join(' / ') || 'Default'
                    return (
                      <TableRow key={v.id}>
                        <TableCell>{name}</TableCell>
                        <TableCell>{formatPrice(v.price)}</TableCell>
                        <TableCell>
                          <Input
                            type="number"
                            className="w-32"
                            min={1}
                            max={v.price - 1}
                            aria-label={`${name} Flash Sale price`}
                            value={rows[v.id]?.price ?? ''}
                            onChange={(e) => setRow(v.id, { price: e.target.value })}
                          />
                        </TableCell>
                        <TableCell>
                          <Input
                            type="number"
                            className="w-32"
                            min={1}
                            aria-label={`${name} units`}
                            required={Boolean(rows[v.id]?.price)}
                            value={rows[v.id]?.units ?? ''}
                            onChange={(e) => setRow(v.id, { units: e.target.value })}
                          />
                        </TableCell>
                      </TableRow>
                    )
                  })}
                </TableBody>
              </Table>
            )}
            <Button type="submit" className="self-start" disabled={offers.length === 0}>
              Schedule Flash Sale
            </Button>
          </FieldSet>
        </CardContent>
      </Card>
    </form>
  )
}
