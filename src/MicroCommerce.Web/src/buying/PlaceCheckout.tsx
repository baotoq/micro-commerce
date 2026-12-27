import type { FormEvent } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { ShoppingCartIcon } from 'lucide-react'
import { Link, useNavigate } from 'react-router'
import { EmptyState, ErrorAlert, Loading } from '@/components/page'
import { Button } from '@/components/ui/button'
import { Card, CardContent } from '@/components/ui/card'
import { FieldLegend, FieldSet } from '@/components/ui/field'
import { Input } from '@/components/ui/input'
import { NativeSelect, NativeSelectOption } from '@/components/ui/native-select'
import { ApiError, sendJson } from '../api'
import { Field, errorMessage, fieldErrors } from '../lib/forms'
import { useSession } from '../session'
import { Totals } from './CartPage'
import { LineSummary } from './Checkouts'
import { useDeliveryAddress } from './deliveryAddress'
import { cartQuery, previewQuery } from './queries'
import { provinces, type Checkout, type DeliveryAddress, type VoucherChoice } from './types'
import { VoucherField } from './VoucherField'
import { useVoucherCodes } from './voucherCodes'

/** Takes the Delivery Address and places a Checkout for the total shown (008). */
export function PlaceCheckout() {
  const { token } = useSession()
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const { address, change, clear } = useDeliveryAddress()
  const { data: cart, error: loadError } = useQuery(cartQuery(token))
  const { codes, clear: clearCodes } = useVoucherCodes()
  // A Shop that left the Cart takes its Voucher along.
  const shopIds = new Set(cart?.lines.map((line) => line.shopId))
  const vouchers: VoucherChoice[] = Object.entries(codes).flatMap(([merchantId, code]) => (shopIds.has(merchantId) ? { merchantId, code } : []))
  const { data: preview, error: previewError } = useQuery(previewQuery(vouchers, token))
  const place = useMutation({
    mutationFn: (expectedTotal: number) =>
      sendJson<Checkout>('/api/checkouts', { token, body: { deliveryAddress: address, expectedTotal, vouchers } }),
    onSuccess: (checkout) => {
      void navigate(`/checkouts/${checkout.id}`)
      clear()
      clearCodes()
    },
    // It emptied the Cart. When it was refused, prices or Availability may have moved: show the total the next try would confirm.
    onSettled: () => queryClient.invalidateQueries({ queryKey: cartQuery(token).queryKey }),
  })

  if (!token) return <EmptyState icon={<ShoppingCartIcon />}>Sign in to check out.</EmptyState>
  const error = place.error ?? loadError ?? previewError
  if (!cart) return error ? <ErrorAlert>{errorMessage(error)}</ErrorAlert> : <Loading />

  const conflict = error instanceof ApiError ? error.type : undefined
  if (cart.lines.length === 0) {
    return (
      <EmptyState icon={<ShoppingCartIcon />}>
        Your Cart is empty. <Link to="/checkouts">See your Checkouts</Link>
      </EmptyState>
    )
  }

  // Until the preview is there, what the Vouchers take off isn't known.
  const totals = vouchers.length > 0 ? preview : { ...cart, discountTotal: 0 }
  const refused = vouchers.length > 0 && preview?.vouchers.some((v) => v.reason)
  const submit = (e: FormEvent) => {
    e.preventDefault()
    if (totals) place.mutate(totals.total)
  }

  const errors = fieldErrors(error)
  const text = (part: Exclude<keyof DeliveryAddress, 'province'>, label: string, maxLength: number, autoComplete: string) => (
    <Field label={label} field={`deliveryAddress.${part}`} errors={errors}>
      <Input value={address[part]} onChange={(e) => change({ [part]: e.target.value })} required maxLength={maxLength} autoComplete={autoComplete} />
    </Field>
  )

  return (
    <section className="flex flex-col gap-6">
      <h2 className="text-2xl font-semibold tracking-tight">Checkout</h2>
      {error && (
        <ErrorAlert>
          {errorMessage(error)} {conflict === 'checkout-open' && <Link to="/checkouts">See the open Checkout</Link>}
          {conflict === 'cart-lines-not-buyable' && <Link to="/cart">Review your Cart</Link>}
        </ErrorAlert>
      )}
      <form onSubmit={submit} className="grid items-start gap-6 lg:grid-cols-[1fr_22rem]">
        <Card>
          <CardContent>
            <FieldSet>
              <FieldLegend>Delivery Address</FieldLegend>
              <div className="grid gap-4 sm:grid-cols-2">
                {text('recipientName', 'Recipient name', 100, 'name')}
                {text('phone', 'Phone', 20, 'tel')}
              </div>
              {text('street', 'Street', 200, 'street-address')}
              <div className="grid gap-4 sm:grid-cols-2">
                {text('ward', 'Ward', 100, 'address-level3')}
                <Field label="Province" field="deliveryAddress.province" errors={errors}>
                  <NativeSelect className="w-full" value={address.province} onChange={(e) => change({ province: e.target.value })} required>
                    <NativeSelectOption value="">Choose a province</NativeSelectOption>
                    {provinces.map((p) => (
                      <NativeSelectOption key={p}>{p}</NativeSelectOption>
                    ))}
                  </NativeSelect>
                </Field>
              </div>
            </FieldSet>
          </CardContent>
        </Card>
        <Card className="lg:sticky lg:top-24">
          <CardContent className="flex flex-col gap-5">
            {[...Map.groupBy(cart.lines, (line) => line.shopName)].map(([shopName, lines]) => (
              <section key={lines[0]!.shopId ?? 'unavailable'} className="flex flex-col gap-2">
                <h3 className="font-medium">{shopName ?? 'No longer available'}</h3>
                <LineSummary lines={lines.map((line) => ({ ...line, total: line.lineTotal }))} />
                {lines[0]!.shopId && (
                  <VoucherField
                    shop={{ id: lines[0]!.shopId, name: shopName! }}
                    vouchers={vouchers}
                    applied={preview?.vouchers.find((v) => v.merchantId === lines[0]!.shopId)}
                  />
                )}
              </section>
            ))}
            {totals && <Totals items={totals.itemsTotal} discount={totals.discountTotal} shipping={totals.shippingTotal} total={totals.total} />}
            {refused && <p className="text-sm text-destructive">Remove the Voucher that can't be used to continue.</p>}
            <Button type="submit" size="lg" disabled={place.isPending || !totals || refused}>
              Place Checkout
            </Button>
          </CardContent>
        </Card>
      </form>
    </section>
  )
}
