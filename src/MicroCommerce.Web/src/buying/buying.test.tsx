import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { act, fireEvent, screen } from '@testing-library/react'
import { useAuth } from 'react-oidc-context'
import { MemoryRouter } from 'react-router'
import { App } from '../App'
import { AppRoutes } from '../router'
import type { Cart, CartLine, Checkout } from './types'
import { renderWithQueries } from '../test/render'

vi.mock('react-oidc-context', () => ({ useAuth: vi.fn() }))

const line: CartLine = {
  variantId: 'v1', quantity: 2, productId: 'p1', productName: 'Mug', optionValues: ['Red'], shopId: 's1', shopName: 'Sunny Mugs',
  unitPrice: 120_000, lineTotal: 240_000, coverImageUrl: '/img/1', availability: null, reason: null,
}
const cart: Cart = { lines: [line], itemsTotal: 240_000, shippingTotal: 30_000, total: 270_000 }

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
      return reply ? Promise.resolve(new Response(JSON.stringify(reply.body), { status: reply.status ?? 200 })) : Promise.reject(new TypeError(`No route ${key}`))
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

const me = { 'GET /api/me': () => ({ body: { accountId: 'a1', displayName: 'Bea', email: null, isPlatformOperator: false } }) }

describe('buying pages', () => {
  beforeEach(() =>
    vi.mocked(useAuth).mockReturnValue({ isAuthenticated: true, user: { access_token: 'token' } } as unknown as ReturnType<typeof useAuth>),
  )
  afterEach(() => {
    vi.useRealTimers()
    vi.unstubAllGlobals()
  })

  it('changes a quantity and shows the new total', async () => {
    const calls = serve({
      ...me,
      'GET /api/cart': () => ({ body: cart }),
      'PUT /api/cart/lines/v1': () => ({ body: { ...cart, lines: [{ ...line, quantity: 3, lineTotal: 360_000 }], total: 390_000 } }),
    })
    open('/cart')

    const quantity = await screen.findByLabelText('Quantity of Mug')
    fireEvent.change(quantity, { target: { value: '3' } })
    fireEvent.blur(quantity)

    expect(await screen.findByText('390,000')).toBeTruthy()
    expect(calls.find((c) => c.key.startsWith('PUT'))?.body).toEqual({ quantity: 3 })
    expect(screen.getByRole('link', { name: 'Go to Checkout' })).toBeTruthy()
  })

  it('groups lines by Shop', async () => {
    serve({
      ...me,
      'GET /api/cart': () => ({
        body: { ...cart, lines: [line, { ...line, variantId: 'v2', shopId: 's2', shopName: 'Bowl Barn' }, { ...line, variantId: 'v3', productName: 'Cup' }] },
      }),
    })
    open('/cart')

    expect((await screen.findAllByRole('heading', { level: 3 })).map((h) => h.textContent)).toEqual(['Sunny Mugs', 'Bowl Barn'])
  })

  it('asks a visitor to sign in and remembers the Product page', async () => {
    const signinRedirect = vi.fn()
    vi.mocked(useAuth).mockReturnValue({ isAuthenticated: false, signinRedirect } as unknown as ReturnType<typeof useAuth>)
    window.history.replaceState({}, '', '/products/p1')
    vi.stubGlobal('EventSource', class extends EventTarget { close() {} })
    serve({
      'GET /api/marketplace/products/p1': () => ({
        body: {
          id: 'p1', name: 'Mug', description: null, category: { id: 'c', name: 'Kitchen' }, options: [], images: [],
          variants: [{ id: 'v1', optionValues: [], price: 1, availability: 1, flashSale: null }], shop: { id: 's1', shopName: 'Sunny Mugs' },
          serverTime: new Date().toISOString(),
        },
      }),
    })
    open('/products/p1')

    fireEvent.click(await screen.findByRole('button', { name: 'Sign in to buy' }))

    expect(signinRedirect).toHaveBeenCalledWith({ state: { returnTo: '/products/p1' } })
  })

  it('explains a marked line and holds back the Checkout', async () => {
    serve({ ...me, 'GET /api/cart': () => ({ body: { ...cart, lines: [{ ...line, availability: 1, reason: 'NotEnoughAvailable' }] } }) })
    open('/cart')

    expect(await screen.findByText('Only 1 available.')).toBeTruthy()
    expect(screen.queryByRole('link', { name: 'Go to Checkout' })).toBeNull()
  })

  it('places a Checkout for the total shown, then opens it', async () => {
    const checkout: Checkout = {
      id: 'c1', status: 'AwaitingPayment', placedAt: new Date().toISOString(), expiresAt: new Date(Date.now() + 15 * 60_000).toISOString(),
      deliveryAddress: { recipientName: 'Bea', phone: '0901234567', street: '12 Lê Lợi', ward: 'Bến Thành', province: 'Hà Nội' },
      itemsTotal: 240_000, shippingTotal: 30_000, total: 270_000, merchants: [],
    }
    const calls = serve({
      ...me,
      'GET /api/cart': () => ({ body: cart }),
      'POST /api/checkouts': () => ({ status: 201, body: checkout }),
      'GET /api/checkouts/c1': () => ({ body: checkout }),
    })
    open('/checkout')

    for (const [label, value] of [['Recipient name', 'Bea'], ['Phone', '0901234567'], ['Street', '12 Lê Lợi'], ['Ward', 'Bến Thành'], ['Province', 'Hà Nội']]) {
      fireEvent.change(await screen.findByLabelText(label!), { target: { value } })
    }
    fireEvent.click(screen.getByRole('button', { name: 'Place Checkout' }))

    expect(await screen.findByText('Awaiting Payment')).toBeTruthy()
    expect(screen.getByText(/expires in 1[45]:/)).toBeTruthy()
    expect(calls.find((c) => c.key.startsWith('POST'))?.body).toEqual({ deliveryAddress: checkout.deliveryAddress, expectedTotal: 270_000 })
  })

  it('keeps the typed Delivery Address while the Buyer looks at the Cart, until the Checkout is placed', async () => {
    const placed = { id: 'c1', status: 'Expired', merchants: [], deliveryAddress: {} }
    serve({
      ...me,
      'GET /health': () => ({ body: {} }),
      'GET /api/cart': () => ({ body: cart }),
      'POST /api/checkouts': () => ({ status: 201, body: placed }),
      'GET /api/checkouts/c1': () => ({ body: placed }),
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
    await screen.findByText('Expired')
    fireEvent.click(screen.getByRole('link', { name: 'Cart (1)' }))
    fireEvent.click(await screen.findByRole('link', { name: 'Go to Checkout' }))
    expect((await recipient()).value).toBe('')
  })

  it("updates the header's count when a line is removed", async () => {
    serve({
      ...me,
      'GET /health': () => ({ body: {} }),
      'GET /api/cart': () => ({ body: cart }),
      'DELETE /api/cart/lines/v1': () => ({ body: { ...cart, lines: [] } }),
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

  it('reads a Checkout again once its payment window ends', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    let status = 'AwaitingPayment'
    const expiresAt = new Date(Date.now() + 60_000).toISOString()
    const calls = serve({ ...me, 'GET /api/checkouts/c1': () => ({ body: { id: 'c1', status, expiresAt, merchants: [], deliveryAddress: {} } }) })
    const reads = () => calls.filter((c) => c.key === 'GET /api/checkouts/c1').length
    open('/checkouts/c1')
    await screen.findByText('Awaiting Payment')

    await act(() => vi.advanceTimersByTimeAsync(50_000))
    expect(reads()).toBe(1)

    status = 'Expired'
    await act(() => vi.advanceTimersByTimeAsync(13_000))
    expect(screen.getByText('Expired')).toBeTruthy()
    const settled = reads()
    await act(() => vi.advanceTimersByTimeAsync(10_000))
    expect(reads()).toBe(settled)
  })

  it('refreshes the total when it changed while checking out', async () => {
    let total = 270_000
    serve({
      ...me,
      'GET /api/cart': () => ({ body: { ...cart, total } }),
      'POST /api/checkouts': () => {
        total = 300_000
        return { status: 409, body: { type: 'checkout-total-changed', title: 'The total changed.' } }
      },
    })
    open('/checkout')

    fireEvent.submit((await screen.findByRole('button', { name: 'Place Checkout' })).closest('form')!)

    expect((await screen.findByRole('alert')).textContent).toContain('The total changed.')
    expect(await screen.findByText('300,000')).toBeTruthy()
  })
})
