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
import { cartQuery } from './queries'
import { provinces, type Checkout, type DeliveryAddress } from './types'

/** Takes the Delivery Address and places a Checkout for the total shown (008). */
export function PlaceCheckout() {
  const { token } = useSession()
  const navigate = useNavigate()
  const queryClient = useQueryClient()
  const { address, change, clear } = useDeliveryAddress()
  const { data: cart, error: loadError } = useQuery(cartQuery(token))
  const place = useMutation({
    mutationFn: (expectedTotal: number) => sendJson<Checkout>('/api/checkouts', { token, body: { deliveryAddress: address, expectedTotal } }),
    onSuccess: (checkout) => {
      void navigate(`/checkouts/${checkout.id}`)
      clear()
    },
    // It emptied the Cart. When it was refused, prices or Availability may have moved: show the total the next try would confirm.
    onSettled: () => queryClient.invalidateQueries({ queryKey: cartQuery(token).queryKey }),
  })

  if (!token) return <EmptyState icon={<ShoppingCartIcon />}>Sign in to check out.</EmptyState>
  const error = place.error ?? loadError
  if (!cart) return error ? <ErrorAlert>{errorMessage(error)}</ErrorAlert> : <Loading />

  const conflict = error instanceof ApiError ? error.type : undefined
  if (cart.lines.length === 0) {
    return (
      <EmptyState icon={<ShoppingCartIcon />}>
        Your Cart is empty. <Link to="/checkouts">See your Checkouts</Link>
      </EmptyState>
    )
  }

  const submit = (e: FormEvent) => {
    e.preventDefault()
    place.mutate(cart.total)
  }

  const errors = fieldErrors(error)
  const text = (part: Exclude<keyof DeliveryAddress, 'province'>, label: string, maxLength: number, autoComplete: string) => (
    <Field label={label} field={`deliveryAddress.${part}`} errors={errors}>
      <Input
        value={address[part]}
        onChange={(e) => change({ [part]: e.target.value })}
        required
        maxLength={maxLength}
        autoComplete={autoComplete}
      />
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
              </section>
            ))}
            <Totals items={cart.itemsTotal} shipping={cart.shippingTotal} total={cart.total} />
            <Button type="submit" className="h-10" disabled={place.isPending}>
              Place Checkout
            </Button>
          </CardContent>
        </Card>
      </form>
    </section>
  )
}
