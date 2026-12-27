import { useCallback, useEffect, useState, type FormEvent } from 'react'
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
    <section className="flex flex-col gap-6">
      <h3 className="text-lg font-semibold tracking-tight">Flash Sales</h3>
      <ScheduleForm onScheduled={load} />
      {error !== null && <ErrorAlert>{errorMessage(error)}</ErrorAlert>}
      {sales?.items.length === 0 && <EmptyState icon={<ZapIcon />}>You have no Flash Sales yet.</EmptyState>}
      <ul className="flex flex-col gap-3">
        {sales?.items.map((sale) => (
          <li key={sale.id} className="flex flex-col gap-3 rounded-xl border p-4 text-sm">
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
      toast.success('The Flash Sale is scheduled.')
      onScheduled()
    } catch (e) {
      setError(e)
    }
    setBusy(false)
  }

  const errors = fieldErrors(error)
  return (
    <form onSubmit={(e) => void submit(e)}>
      <Card>
        <CardContent>
          <FieldSet disabled={busy} className="min-w-0">
            <FieldLegend>Schedule a Flash Sale</FieldLegend>
            {error !== null && <ErrorAlert>{errors['offers']?.join(' ') ?? errorMessage(error)}</ErrorAlert>}
            <div className="grid items-start gap-4 sm:grid-cols-2">
              <Field label="Product" field="product" errors={errors}>
                <NativeSelect className="w-full" value={product?.id ?? ''} onChange={(e) => choose(e.target.value)} required>
                  <NativeSelectOption value="">Choose a Published Product…</NativeSelectOption>
                  {products.map((p) => (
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
