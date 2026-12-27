import { useState, type FormEvent } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { cn } from 'cn'
import { TicketPercentIcon } from 'lucide-react'
import { toast } from 'sonner'
import { ConfirmButton } from '@/components/confirm'
import { EmptyState, ErrorAlert } from '@/components/page'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Card, CardContent } from '@/components/ui/card'
import { FieldLegend, FieldSet } from '@/components/ui/field'
import { Input } from '@/components/ui/input'
import { NativeSelect, NativeSelectOption } from '@/components/ui/native-select'
import { ApiError, sendJson } from '../api'
import { conflictMessage, errorMessage, Field, fieldErrors } from '../lib/forms'
import { formatPrice } from '../lib/price'
import { useSession } from '../session'
import { vouchersQuery } from './queries'
import { conflictMessages, type Voucher, type VoucherTerms } from './types'

function discountText(v: VoucherTerms): string {
  if (v.discountAmount !== null) return `${formatPrice(v.discountAmount)} off`
  return `${v.discountPercent}% off${v.discountLimit === null ? '' : `, at most ${formatPrice(v.discountLimit)}`}`
}

/** The Merchant's own Vouchers: how often each is used, and a form to create or change one (022). */
export function Vouchers() {
  const { token } = useSession()
  const queryClient = useQueryClient()
  const { data: vouchers, error: loadError } = useQuery(vouchersQuery(token))
  const [editing, setEditing] = useState<Voucher | null>(null)
  const end = useMutation({
    mutationFn: (voucher: Voucher) => sendJson(`/api/merchant/vouchers/${voucher.id}/end`, { token }),
    onSuccess: (_, voucher) => {
      toast.success(`Voucher ${voucher.code} has ended.`)
      return queryClient.invalidateQueries({ queryKey: vouchersQuery(token).queryKey })
    },
  })
  const error = end.error ?? loadError

  return (
    <section className="flex flex-col gap-6">
      <h3 className="text-lg font-semibold tracking-tight">Vouchers</h3>
      <VoucherForm key={editing ? `${editing.id}-${editing.version}` : 'new'} voucher={editing} onDone={() => setEditing(null)} />
      {error && <ErrorAlert>{errorMessage(error)}</ErrorAlert>}
      {vouchers?.items.length === 0 && <EmptyState icon={<TicketPercentIcon />}>You have no Vouchers yet.</EmptyState>}
      <ul className="flex flex-col gap-3">
        {vouchers?.items.map((v) => (
          <li
            key={v.id}
            aria-label={`Voucher ${v.code}`}
            className="flex flex-wrap items-center gap-x-4 gap-y-3 rounded-4xl bg-card p-6 text-sm shadow-md ring-1 ring-foreground/5 dark:ring-foreground/10"
          >
            <div className="flex min-w-60 flex-1 flex-col gap-1">
              <div className="flex flex-wrap items-center gap-x-3 gap-y-1">
                <span className="text-base font-semibold tracking-wide">{v.code}</span>
                <Badge variant={v.status === 'Scheduled' ? 'outline' : 'secondary'} className={cn(v.status === 'Running' && 'bg-sale text-background')}>
                  {v.status}
                </Badge>
              </div>
              <span>
                {discountText(v)}
                {v.minimumSpend !== null && ` · minimum spend ${formatPrice(v.minimumSpend)}`}
              </span>
              <span className="text-muted-foreground">
                {new Date(v.startsAt).toLocaleString()} to {new Date(v.endsAt).toLocaleString()}
              </span>
            </div>
            <span className="text-muted-foreground tabular-nums">
              {v.used} of {v.totalUses} used · {v.usesPerAccount} per Account
            </span>
            {v.status !== 'Ended' && (
              <div className="flex gap-2">
                <Button variant="outline" size="sm" onClick={() => setEditing(v)}>
                  Change
                </Button>
                <ConfirmButton
                  trigger={<Button variant="outline" size="sm" disabled={end.isPending} />}
                  title={`End Voucher ${v.code}?`}
                  description="Buyers can't use it any more. Checkouts already placed keep it."
                  action="End Voucher"
                  onConfirm={() => end.mutate(v)}
                >
                  End now
                </ConfirmButton>
              </div>
            )}
          </li>
        ))}
      </ul>
    </section>
  )
}

/** An ISO time as a datetime-local input shows it: this computer's time, to the minute. */
function toLocalInput(iso: string): string {
  if (!iso) return ''
  const date = new Date(iso)
  return new Date(date.getTime() - date.getTimezoneOffset() * 60_000).toISOString().slice(0, 16)
}

const text = (n: number | null | undefined) => (n == null ? '' : String(n))

/** Creates a Voucher, or changes the given one. Once used, only its end and total uses are open. */
function VoucherForm({ voucher, onDone }: { voucher: Voucher | null; onDone: () => void }) {
  const { token } = useSession()
  const queryClient = useQueryClient()
  const [form, setForm] = useState(() => ({
    code: voucher?.code ?? '',
    kind: voucher && voucher.discountAmount !== null ? 'amount' : 'percent',
    discount: text(voucher?.discountAmount ?? voucher?.discountPercent),
    discountLimit: text(voucher?.discountLimit),
    minimumSpend: text(voucher?.minimumSpend),
    startsAt: voucher?.startsAt ?? '',
    endsAt: voucher?.endsAt ?? '',
    totalUses: text(voucher?.totalUses),
    usesPerAccount: text(voucher?.usesPerAccount ?? 1),
  }))
  const save = useMutation({
    mutationFn: (terms: VoucherTerms) =>
      voucher
        ? sendJson(`/api/merchant/vouchers/${voucher.id}`, { token, method: 'PUT', body: { ...terms, version: voucher.version } })
        : sendJson('/api/merchant/vouchers', { token, body: terms }),
    onSuccess: (_, terms) => {
      toast.success(`Voucher ${terms.code.trim().toUpperCase()} is ${voucher ? 'changed' : 'created'}.`)
      if (!voucher) setForm((f) => ({ ...f, code: '' }))
      onDone()
      return queryClient.invalidateQueries({ queryKey: vouchersQuery(token).queryKey })
    },
  })

  const used = voucher !== null && voucher.used > 0
  const percent = form.kind === 'percent'
  const change = (part: Partial<typeof form>) => setForm((f) => ({ ...f, ...part }))
  const input = (name: 'code' | 'discount' | 'discountLimit' | 'minimumSpend' | 'totalUses' | 'usesPerAccount') => ({
    value: form[name],
    onChange: (e: { target: { value: string } }) => change({ [name]: e.target.value }),
  })
  // Kept as an exact time, because what isn't touched must be sent back unchanged.
  const time = (name: 'startsAt' | 'endsAt') => ({
    type: 'datetime-local',
    value: toLocalInput(form[name]),
    onChange: (e: { target: { value: string } }) => change({ [name]: e.target.value && new Date(e.target.value).toISOString() }),
  })
  const optional = (value: string) => (value ? Number(value) : null)

  const submit = (e: FormEvent) => {
    e.preventDefault()
    save.mutate({
      code: form.code,
      discountAmount: percent ? null : Number(form.discount),
      discountPercent: percent ? Number(form.discount) : null,
      discountLimit: percent ? optional(form.discountLimit) : null,
      minimumSpend: optional(form.minimumSpend),
      startsAt: form.startsAt || new Date().toISOString(),
      endsAt: form.endsAt,
      totalUses: Number(form.totalUses),
      usesPerAccount: Number(form.usesPerAccount),
    })
  }

  const errors = fieldErrors(save.error)
  const known = save.error instanceof ApiError && save.error.status === 400
  return (
    <form onSubmit={submit}>
      <Card>
        <CardContent>
          <FieldSet disabled={save.isPending} className="min-w-0">
            <FieldLegend>{voucher ? `Change Voucher ${voucher.code}` : 'Create a Voucher'}</FieldLegend>
            {save.error && !known && <ErrorAlert>{conflictMessage(save.error, conflictMessages)}</ErrorAlert>}
            {used && <p className="text-sm text-muted-foreground">It is already used, so it can only end earlier or get more uses.</p>}
            <div className="grid items-start gap-4 sm:grid-cols-2 lg:grid-cols-3">
              <Field label="Code" field="code" errors={errors}>
                <Input
                  {...input('code')}
                  className="uppercase"
                  disabled={used}
                  required
                  minLength={4}
                  maxLength={20}
                  pattern="[A-Za-z0-9]+"
                  title="4 to 20 letters (A to Z) and digits"
                  autoComplete="off"
                />
              </Field>
              <Field label="Discount type" field="kind" errors={errors}>
                <NativeSelect className="w-full" value={form.kind} disabled={used} onChange={(e) => change({ kind: e.target.value })}>
                  <NativeSelectOption value="percent">Percentage</NativeSelectOption>
                  <NativeSelectOption value="amount">Amount</NativeSelectOption>
                </NativeSelect>
              </Field>
              <Field label={percent ? 'Percent off' : 'Amount off'} field={percent ? 'discountPercent' : 'discountAmount'} errors={errors}>
                <Input {...input('discount')} type="number" min={1} max={percent ? 90 : undefined} disabled={used} required />
              </Field>
              {percent && (
                <Field label="Takes off at most (empty: no limit)" field="discountLimit" errors={errors}>
                  <Input {...input('discountLimit')} type="number" min={1} disabled={used} />
                </Field>
              )}
              <Field label="Minimum spend (empty: none)" field="minimumSpend" errors={errors}>
                <Input {...input('minimumSpend')} type="number" min={0} disabled={used} />
              </Field>
              <Field label="Starts (empty: now)" field="startsAt" errors={errors}>
                <Input {...time('startsAt')} disabled={used} />
              </Field>
              <Field label="Ends" field="endsAt" errors={errors}>
                {/* Focused so that the page scrolls up to the form. */}
                <Input {...time('endsAt')} autoFocus={voucher !== null} max={used ? toLocalInput(voucher.endsAt) : undefined} required />
              </Field>
              <Field label="Total uses" field="totalUses" errors={errors}>
                <Input {...input('totalUses')} type="number" min={used ? voucher.totalUses : 1} max={1_000_000} required />
              </Field>
              <Field label="Uses per Account" field="usesPerAccount" errors={errors}>
                <Input {...input('usesPerAccount')} type="number" min={1} max={1_000_000} disabled={used} required />
              </Field>
            </div>
            <div className="flex gap-2">
              <Button type="submit">{voucher ? 'Save Voucher' : 'Create Voucher'}</Button>
              {voucher && (
                <Button type="button" variant="ghost" onClick={onDone}>
                  Cancel
                </Button>
              )}
            </div>
          </FieldSet>
        </CardContent>
      </Card>
    </form>
  )
}
