import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { act, fireEvent, screen } from '@testing-library/react'
import { useAuth } from 'react-oidc-context'
import { MemoryRouter } from 'react-router'
import { App } from '../App'
import { leaveTo } from '../lib/leave'
import { AppRoutes } from '../router'
import type { Cart, CartLine, Order } from './types'
import { renderWithQueries } from '../test/render'
import { tokenOf } from '../test/token'

vi.mock('react-oidc-context', async (original) => ({ ...(await original<object>()), useAuth: vi.fn() }))
vi.mock('../lib/leave', () => ({ leaveTo: vi.fn() }))

const line: CartLine = {
  productId: 'p1',
  quantity: 2,
  productName: 'Mug',
  unitPrice: 120_000,
  lineTotal: 240_000,
  coverImageId: 'i1',
  availability: null,
  reason: null,
}
const cart: Cart = { lines: [line], itemsTotal: 240_000, shippingFee: 30_000, total: 270_000 }

type Reply = { status?: number; body: unknown }

/** Answers "METHOD /path"; records every call. */
function serve(routes: Record<string, () => Reply>) {
  const calls: { key: string; body: unknown }[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn((input: RequestInfo | URL, init?: RequestInit) => {
      const key = `${init?.method ?? 'GET'} ${String(input)}`
      calls.push({ key, body: init?.body ? JSON.parse(String(init.body)) : undefined })
      const reply = routes[key]?.()
      return reply
        ? Promise.resolve(new Response(JSON.stringify(reply.body), { status: reply.status ?? 200 }))
        : Promise.reject(new TypeError(`No route ${key}`))
    }),
  )
  return calls
}

function open(path: string) {
  renderWithQueries(
    <MemoryRouter initialEntries={[path]}>
      <AppRoutes />
    </MemoryRouter>,
  )
}

describe('buying pages', () => {
  beforeEach(() =>
    vi
      .mocked(useAuth)
      .mockReturnValue({ isAuthenticated: true, user: { access_token: tokenOf() } } as unknown as ReturnType<typeof useAuth>),
  )
  afterEach(() => {
    vi.useRealTimers()
    vi.unstubAllGlobals()
  })

  it('changes a quantity and shows the new total', async () => {
    const calls = serve({
      'GET /api/cart': () => ({ body: cart }),
      'PUT /api/cart/lines/p1': () => ({ body: { ...cart, lines: [{ ...line, quantity: 3, lineTotal: 360_000 }], total: 390_000 } }),
    })
    open('/cart')

    const quantity = await screen.findByLabelText('Quantity of Mug')
    fireEvent.change(quantity, { target: { value: '3' } })
    fireEvent.blur(quantity)

    expect(await screen.findByText('390,000')).toBeTruthy()
    expect(calls.find((c) => c.key.startsWith('PUT'))?.body).toEqual({ quantity: 3 })
    expect(screen.getByRole('link', { name: 'Go to Checkout' })).toBeTruthy()
  })

  it('asks a visitor to sign in and remembers the Product page', async () => {
    const signinRedirect = vi.fn()
    vi.mocked(useAuth).mockReturnValue({ isAuthenticated: false, signinRedirect } as unknown as ReturnType<typeof useAuth>)
    window.history.replaceState({}, '', '/products/p1')
    serve({
      'GET /api/catalog/shop/products/p1': () => ({
        body: {
          id: 'p1',
          name: 'Mug',
          description: null,
          category: { id: 'c', name: 'Kitchen' },
          price: 1,
          imageIds: [],
        },
      }),
    })
    open('/products/p1')

    fireEvent.click(await screen.findByRole('button', { name: 'Sign in to buy' }))

    expect(signinRedirect).toHaveBeenCalledWith({ state: { returnTo: '/products/p1' } })
  })

  it('explains a marked line and holds back the checkout', async () => {
    serve({ 'GET /api/cart': () => ({ body: { ...cart, lines: [{ ...line, availability: 1, reason: 'NotEnoughAvailable' }] } }) })
    open('/cart')

    expect(await screen.findByText('Only 1 available.')).toBeTruthy()
    expect(screen.queryByRole('link', { name: 'Go to Checkout' })).toBeNull()
  })

  it('places an Order for the total shown, then opens it', async () => {
    const order: Order = {
      id: 'o1',
      status: 'AwaitingPayment',
      placedAt: new Date().toISOString(),
      expiresAt: new Date(Date.now() + 15 * 60_000).toISOString(),
      deliveryAddress: { recipientName: 'Bea', phone: '0901234567', street: '12 Lê Lợi', ward: 'Bến Thành', province: 'Hà Nội' },
      itemsTotal: 240_000,
      shippingFee: 30_000,
      total: 270_000,
      lines: [],
      paidAt: null,
      deliveredAt: null,
    }
    const calls = serve({
      'GET /api/cart': () => ({ body: cart }),
      'POST /api/checkout/orders': () => ({ status: 201, body: order }),
      'GET /api/checkout/orders/o1': () => ({ body: order }),
    })
    open('/checkout')

    for (const [label, value] of [
      ['Recipient name', 'Bea'],
      ['Phone', '0901234567'],
      ['Street', '12 Lê Lợi'],
      ['Ward', 'Bến Thành'],
      ['Province', 'Hà Nội'],
    ]) {
      fireEvent.change(await screen.findByLabelText(label!), { target: { value } })
    }
    fireEvent.click(screen.getByRole('button', { name: 'Place Order' }))

    expect(await screen.findByText('Awaiting Payment')).toBeTruthy()
    expect(screen.getByText(/time left to pay: 1[45]:/)).toBeTruthy()
    expect(calls.find((c) => c.key.startsWith('POST'))?.body).toEqual({ deliveryAddress: order.deliveryAddress, expectedTotal: 270_000 })
  })

  it('keeps the typed Delivery Address while the Buyer looks at the Cart, until the Order is placed', async () => {
    const placed = { id: 'o1', status: 'Cancelled', lines: [], deliveryAddress: {} }
    serve({
      'GET /api/cart': () => ({ body: cart }),
      'POST /api/checkout/orders': () => ({ status: 201, body: placed }),
      'GET /api/checkout/orders/o1': () => ({ body: placed }),
    })
    renderWithQueries(
      <MemoryRouter initialEntries={['/cart']}>
        <App />
      </MemoryRouter>,
    )
    const recipient = () => screen.findByLabelText<HTMLInputElement>('Recipient name')

    fireEvent.click(await screen.findByRole('link', { name: 'Go to Checkout' }))
    fireEvent.change(await recipient(), { target: { value: 'Bea' } })
    fireEvent.click(await screen.findByRole('link', { name: 'Cart (1)' }))
    fireEvent.click(await screen.findByRole('link', { name: 'Go to Checkout' }))
    expect((await recipient()).value).toBe('Bea')

    fireEvent.submit((await recipient()).closest('form')!)
    await screen.findByText('Cancelled')
    fireEvent.click(screen.getByRole('link', { name: 'Cart (1)' }))
    fireEvent.click(await screen.findByRole('link', { name: 'Go to Checkout' }))
    expect((await recipient()).value).toBe('')
  })

  it("updates the header's count when a line is removed", async () => {
    serve({
      'GET /api/cart': () => ({ body: cart }),
      'DELETE /api/cart/lines/p1': () => ({ body: { ...cart, lines: [] } }),
    })
    renderWithQueries(
      <MemoryRouter initialEntries={['/cart']}>
        <App />
      </MemoryRouter>,
    )
    await screen.findByRole('link', { name: 'Cart (1)' })

    fireEvent.click(await screen.findByRole('button', { name: 'Remove Mug' }))

    expect(await screen.findByRole('link', { name: 'Cart (0)' })).toBeTruthy()
    expect(screen.getByText(/Your Cart is empty/)).toBeTruthy()
  })

  it('reads an Order again once its payment window ends', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    let status = 'AwaitingPayment'
    const expiresAt = new Date(Date.now() + 60_000).toISOString()
    const calls = serve({
      'GET /api/checkout/orders/o1': () => ({ body: { id: 'o1', status, expiresAt, lines: [], deliveryAddress: {} } }),
    })
    const reads = () => calls.filter((c) => c.key === 'GET /api/checkout/orders/o1').length
    open('/orders/o1')
    await screen.findByText('Awaiting Payment')

    await act(() => vi.advanceTimersByTimeAsync(50_000))
    expect(reads()).toBe(1)

    status = 'Cancelled'
    await act(() => vi.advanceTimersByTimeAsync(13_000))
    expect(screen.getByText('Cancelled')).toBeTruthy()
    const settled = reads()
    await act(() => vi.advanceTimersByTimeAsync(10_000))
    expect(reads()).toBe(settled)
  })

  describe('paying', () => {
    const awaiting = {
      id: 'o1',
      status: 'AwaitingPayment',
      expiresAt: new Date(Date.now() + 15 * 60_000).toISOString(),
      paidAt: null,
      total: 270_000,
      lines: [],
      deliveryAddress: {},
    }
    const unpaid = { paidAt: null, attempts: [] as unknown[], refunds: [] as unknown[] }

    it('sends the Buyer to the payment provider', async () => {
      const calls = serve({
        'GET /api/checkout/orders/o1': () => ({ body: awaiting }),
        'GET /api/payment/payments/o1': () => ({ body: unpaid }),
        'POST /api/payment/payments/o1/attempts': () => ({ status: 201, body: { attemptId: 'a1', redirectUrl: '/simulated-provider/a1' } }),
      })
      open('/orders/o1')

      fireEvent.click(await screen.findByRole('button', { name: 'Pay 270,000' }))

      await vi.waitFor(() => expect(leaveTo).toHaveBeenCalledWith('/simulated-provider/a1'))
      expect(calls.filter((c) => c.key.startsWith('POST'))).toHaveLength(1)
    })

    it('says that the last payment failed and offers another try', async () => {
      serve({
        'GET /api/checkout/orders/o1': () => ({ body: awaiting }),
        'GET /api/payment/payments/o1': () => ({ body: { ...unpaid, attempts: [{ id: 'a1', status: 'Failed' }] } }),
      })
      open('/orders/o1')

      expect((await screen.findByRole('alert')).textContent).toContain("didn't go through")
      expect(screen.getByRole('button', { name: 'Pay 270,000' })).toBeTruthy()
    })

    it('says when the provider cannot be reached', async () => {
      serve({
        'GET /api/checkout/orders/o1': () => ({ body: awaiting }),
        'GET /api/payment/payments/o1': () => ({ body: unpaid }),
        'POST /api/payment/payments/o1/attempts': () => ({
          status: 503,
          body: { type: 'payment-unavailable', title: "Payment isn't available right now." },
        }),
      })
      open('/orders/o1')

      fireEvent.click(await screen.findByRole('button', { name: 'Pay 270,000' }))

      expect((await screen.findByRole('alert')).textContent).toContain("Payment isn't available right now.")
      expect(screen.getByRole<HTMLButtonElement>('button', { name: 'Pay 270,000' }).disabled).toBe(false)
    })

    it('waits until Payment knows the Order', async () => {
      vi.useFakeTimers({ shouldAdvanceTime: true })
      let reply: Reply = { status: 404, body: {} }
      serve({ 'GET /api/checkout/orders/o1': () => ({ body: awaiting }), 'GET /api/payment/payments/o1': () => reply })
      open('/orders/o1')
      expect(await screen.findByText('Getting the payment ready.')).toBeTruthy()
      const pay = () => screen.getByRole<HTMLButtonElement>('button', { name: 'Pay 270,000' })
      expect(pay().disabled).toBe(true)

      reply = { body: unpaid }
      await act(() => vi.advanceTimersByTimeAsync(1500))

      expect(pay().disabled).toBe(false)
    })

    it('waits for the confirmation, then shows that it is Paid', async () => {
      vi.useFakeTimers({ shouldAdvanceTime: true })
      let order: object = awaiting
      let payment: object = { ...unpaid, attempts: [{ id: 'a1', status: 'InProgress' }] }
      serve({ 'GET /api/checkout/orders/o1': () => ({ body: order }), 'GET /api/payment/payments/o1': () => ({ body: payment }) })
      open('/orders/o1')
      expect(await screen.findByText(/Waiting for the payment provider/)).toBeTruthy()

      // Payment knows it a moment before the Order does.
      const paidAt = new Date().toISOString()
      payment = { ...unpaid, paidAt, attempts: [{ id: 'a1', status: 'Succeeded' }] }
      await act(() => vi.advanceTimersByTimeAsync(2500))
      expect(screen.getByText(/The Order is being updated/)).toBeTruthy()
      expect(screen.queryByRole('button', { name: /Pay/ })).toBeNull()

      order = { ...awaiting, status: 'Paid', paidAt }
      await act(() => vi.advanceTimersByTimeAsync(1500))

      expect(screen.getByText('Paid')).toBeTruthy()
      expect(screen.getByText(/Your payment arrived on/)).toBeTruthy()
    })

    it('shows a Refund until it is complete', async () => {
      vi.useFakeTimers({ shouldAdvanceTime: true })
      const refund = { id: 'r1', amount: 270_000, cause: 'TooLate', completedAt: null as string | null }
      serve({
        'GET /api/checkout/orders/o1': () => ({ body: { ...awaiting, status: 'Cancelled' } }),
        'GET /api/payment/payments/o1': () => ({ body: { ...unpaid, attempts: [{ id: 'a1', status: 'Abandoned' }], refunds: [refund] } }),
      })
      open('/orders/o1')
      expect(await screen.findByText('Refund in progress')).toBeTruthy()
      expect(screen.getByText(/after its time was up/)).toBeTruthy()

      refund.completedAt = new Date().toISOString()
      await act(() => vi.advanceTimersByTimeAsync(2500))

      expect(screen.getByText(/^Refunded on/)).toBeTruthy()
    })

    it('decides at the simulated provider and returns', async () => {
      const calls = serve({
        'GET /api/payment/simulated-provider/payments/a1': () => ({
          body: { attemptId: 'a1', amount: 270_000, returnPath: '/orders/o1', status: 'Open' },
        }),
        'POST /api/payment/simulated-provider/payments/a1/decision': () => ({ body: {} }),
        'GET /api/checkout/orders/o1': () => ({ body: awaiting }),
        'GET /api/payment/payments/o1': () => ({ body: { ...unpaid, attempts: [{ id: 'a1', status: 'InProgress' }] } }),
      })
      open('/simulated-provider/a1')

      fireEvent.change(await screen.findByLabelText('Delay in seconds'), { target: { value: '30' } })
      fireEvent.change(screen.getByLabelText('Times sent'), { target: { value: '2' } })
      fireEvent.click(screen.getByRole('button', { name: 'Approve' }))

      expect(await screen.findByText(/Waiting for the payment provider/)).toBeTruthy()
      expect(calls.find((c) => c.key.startsWith('POST'))?.body).toEqual({ approve: true, delaySeconds: 30, times: 2 })
    })
  })

  it('refreshes the total when it changed while checking out', async () => {
    let total = 270_000
    serve({
      'GET /api/cart': () => ({ body: { ...cart, total } }),
      'POST /api/checkout/orders': () => {
        total = 300_000
        return { status: 409, body: { type: 'order-total-changed', title: 'The total changed.' } }
      },
    })
    open('/checkout')

    fireEvent.submit((await screen.findByRole('button', { name: 'Place Order' })).closest('form')!)

    expect((await screen.findByRole('alert')).textContent).toContain('The total changed.')
    expect(await screen.findByText('300,000')).toBeTruthy()
  })
})
