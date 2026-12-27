import { useState } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { TicketPercentIcon, XIcon } from 'lucide-react'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { errorMessage, FieldMessages } from '../lib/forms'
import { formatPrice } from '../lib/price'
import { useSession } from '../session'
import { previewCheckout, previewQuery } from './queries'
import type { CheckoutPreview, VoucherChoice } from './types'
import { useVoucherCodes } from './voucherCodes'

type Result = CheckoutPreview['vouchers'][number]

function refusalText({ reason, minimumSpend }: Result): string | null {
  switch (reason) {
    case null:
      return null
    case 'Unknown':
      return 'This Shop has no Voucher with that code.'
    case 'NotStarted':
      return "This Voucher hasn't started yet."
    case 'Ended':
      return 'This Voucher has ended.'
    case 'UsedUp':
      return 'This Voucher is used up.'
    case 'AlreadyUsed':
      return "You've already used this Voucher."
    case 'BelowMinimum':
      return minimumSpend === null ? 'This Shop has nothing in the Checkout.' : `Spend at least ${formatPrice(minimumSpend)} at this Shop to use it.`
  }
}

/** Applies one Shop's Voucher to the Checkout, or shows the applied one. A code is only applied once the API accepts it. */
export function VoucherField({ shop, vouchers, applied }: { shop: { id: string; name: string }; vouchers: VoucherChoice[]; applied: Result | undefined }) {
  const { token } = useSession()
  const queryClient = useQueryClient()
  const { apply, remove } = useVoucherCodes()
  const [typed, setTyped] = useState('')
  const attempt = useMutation({
    mutationFn: async (code: string) => {
      const choices = [...vouchers.filter((v) => v.merchantId !== shop.id), { merchantId: shop.id, code }]
      const preview = await previewCheckout(choices, token)
      return { choices, preview, result: preview.vouchers.find((v) => v.merchantId === shop.id)! }
    },
    onSuccess: ({ choices, preview, result }, code) => {
      if (result.reason) return
      queryClient.setQueryData(previewQuery(choices, token).queryKey, preview)
      apply(shop.id, code)
      setTyped('')
    },
  })

  const current = vouchers.find((v) => v.merchantId === shop.id)
  if (current) {
    const refusal = applied && refusalText(applied)
    return (
      <div className="flex flex-col gap-1 text-sm">
        <div className="flex items-center gap-2">
          <TicketPercentIcon className="size-4 text-muted-foreground" />
          <span className="font-medium">{current.code}</span>
          {applied && !refusal && <span className="ml-auto text-sale tabular-nums">−{formatPrice(applied.discount)}</span>}
          <Button
            type="button"
            variant="ghost"
            size="icon-sm"
            className={refusal || !applied ? 'ml-auto' : undefined}
            aria-label={`Remove Voucher ${current.code}`}
            onClick={() => {
              attempt.reset()
              remove(shop.id)
            }}
          >
            <XIcon />
          </Button>
        </div>
        <FieldMessages messages={refusal ? [refusal] : []} />
      </div>
    )
  }

  const code = typed.trim().toUpperCase()
  const submit = () => code && !attempt.isPending && attempt.mutate(code)
  const problem = attempt.error ? errorMessage(attempt.error) : attempt.data && refusalText(attempt.data.result)
  return (
    <div className="flex flex-col gap-1">
      <div className="flex gap-2">
        <Input
          aria-label={`Voucher code for ${shop.name}`}
          placeholder="Voucher code"
          className="uppercase placeholder:normal-case"
          maxLength={20}
          autoComplete="off"
          aria-invalid={Boolean(problem)}
          value={typed}
          onChange={(e) => {
            setTyped(e.target.value)
            attempt.reset()
          }}
          // The field is inside the Checkout's form, which Enter would place.
          onKeyDown={(e) => {
            if (e.key !== 'Enter') return
            e.preventDefault()
            submit()
          }}
        />
        <Button type="button" variant="outline" disabled={!code || attempt.isPending} onClick={submit}>
          Apply
        </Button>
      </div>
      <FieldMessages messages={problem ? [problem] : []} />
    </div>
  )
}
