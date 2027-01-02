import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { fireEvent, screen } from '@testing-library/react'
import { useAuth } from 'react-oidc-context'
import { MemoryRouter } from 'react-router'
import type { Order } from '../buying/types'
import { AppRoutes } from '../router'
import { renderWithQueries } from '../test/render'
import { tokenOf } from '../test/token'

vi.mock('react-oidc-context', () => ({ useAuth: vi.fn() }))

const paid: Order = {
  id: 'o1',
  status: 'Paid',
  placedAt: '2026-12-27T09:00:00Z',
  expiresAt: '2026-12-27T09:15:00Z',
  paidAt: '2026-12-27T09:02:00Z',
  deliveredAt: null,
  deliveryAddress: { recipientName: 'Bea', phone: '0901234567', street: '12 Lê Lợi', ward: 'Bến Thành', province: 'Hà Nội' },
  itemsTotal: 240_000,
  shippingFee: 30_000,
  total: 270_000,
  lines: [{ productId: 'p1', productName: 'Mug', unitPrice: 120_000, quantity: 2 }],
}

const calls: string[] = []

function open(path: string, isAdmin: boolean, reply: (method: string, url: string) => Response) {
  const user = { access_token: tokenOf({ name: 'Ada', roles: isAdmin ? ['admin'] : [] }) }
  vi.mocked(useAuth).mockReturnValue({ isAuthenticated: true, user } as unknown as ReturnType<typeof useAuth>)
  vi.stubGlobal(
    'fetch',
    vi.fn((url: string, init?: RequestInit) => {
      const method = init?.method ?? 'GET'
      calls.push(`${method} ${url}`)
      return Promise.resolve(reply(method, url))
    }),
  )
  renderWithQueries(
    <MemoryRouter initialEntries={[path]}>
      <AppRoutes />
    </MemoryRouter>,
  )
}

const page = (items: Order[]) => Response.json({ items, page: 1, pageSize: 20, totalCount: items.length })

describe('AdminArea', () => {
  beforeEach(() => {
    calls.length = 0
  })
  afterEach(() => vi.unstubAllGlobals())

  it('is for Admins only', async () => {
    open('/admin/orders', false, () => page([paid]))

    expect(await screen.findByText('Only Admins can use this area.')).toBeTruthy()
    expect(calls).toEqual([])
  })

  it('marks a Paid Order as delivered, after a confirmation', async () => {
    let order = paid
    open('/admin/orders', true, (method) => {
      if (method === 'GET') return page([order])
      order = { ...paid, status: 'Delivered', deliveredAt: '2026-12-28T09:00:00Z' }
      return Response.json(order)
    })

    fireEvent.click(await screen.findByRole('button', { name: 'Mark as delivered' }))
    expect(calls).not.toContain('POST /api/checkout/admin/orders/o1/deliver')
    fireEvent.click((await screen.findAllByRole('button', { name: 'Mark as delivered' })).at(-1)!)

    expect(await screen.findByText(/^Delivered on/)).toBeTruthy()
    expect(calls).toContain('POST /api/checkout/admin/orders/o1/deliver')
    expect(screen.queryByRole('button', { name: 'Mark as delivered' })).toBeNull()
  })

  it('says why an Order can’t be marked as delivered', async () => {
    open('/admin/orders', true, (method) =>
      method === 'GET'
        ? page([paid])
        : Response.json({ type: 'order-not-paid', title: 'Only a Paid Order can be delivered.' }, { status: 409 }),
    )

    fireEvent.click(await screen.findByRole('button', { name: 'Mark as delivered' }))
    fireEvent.click((await screen.findAllByRole('button', { name: 'Mark as delivered' })).at(-1)!)

    expect((await screen.findByRole('alert')).textContent).toContain('Only a Paid Order can be delivered.')
  })

  it('shows only the Orders with the chosen status', async () => {
    open('/admin/orders', true, (_, url) => page(url.includes('status=Cancelled') ? [] : [paid]))
    await screen.findByText('2 × Mug')

    fireEvent.change(screen.getByLabelText('Status'), { target: { value: 'Cancelled' } })

    expect(await screen.findByText('No Orders here.')).toBeTruthy()
    expect(calls.at(-1)).toBe('GET /api/checkout/admin/orders?page=1&status=Cancelled')
  })
})
