import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { fireEvent, screen, within } from '@testing-library/react'
import { useAuth } from 'react-oidc-context'
import { MemoryRouter } from 'react-router'
import { App } from '../App'
import { renderWithQueries } from '../test/render'
import type { ProductDetail } from './types'

vi.mock('react-oidc-context', () => ({ useAuth: vi.fn() }))

const product: ProductDetail = {
  id: 'p1',
  name: 'Stoneware mug',
  description: null,
  category: { id: 'c1', name: 'Kitchen' },
  options: [{ name: 'Size', values: ['Small', 'Large'] }],
  variants: [
    { id: 'v1', optionValues: ['Small'], price: 90_000, availability: 5 },
    { id: 'v2', optionValues: ['Large'], price: 120_000, availability: 0 },
  ],
  images: [],
  shop: { id: 's1', shopName: 'Sunny Mugs' },
}

const open = () =>
  renderWithQueries(
    <MemoryRouter initialEntries={['/products/p1']}>
      <App />
    </MemoryRouter>,
  )

const serve = (response: () => Response) =>
  vi.stubGlobal(
    'fetch',
    vi.fn((input: RequestInfo | URL) => Promise.resolve(String(input) === '/api/marketplace/products/p1' ? response() : Response.json([]))),
  )

describe('ProductPage', () => {
  beforeEach(() => {
    vi.mocked(useAuth).mockReturnValue({ isLoading: false, isAuthenticated: false, user: null } as unknown as ReturnType<typeof useAuth>)
  })
  afterEach(() => {
    vi.unstubAllGlobals()
  })

  it('shows the price and Availability of the chosen Variant', async () => {
    serve(() => Response.json(product))
    open()
    await screen.findByRole('heading', { name: 'Stoneware mug' })
    expect(screen.getByText('· 5 available').textContent).toBe('90,000 · 5 available')

    fireEvent.click(within(screen.getByRole('group', { name: 'Size' })).getByRole('button', { name: 'Large' }))
    expect(screen.getByText('· Sold out').textContent).toBe('120,000 · Sold out')
  })

  it('says when the Product is not available', async () => {
    serve(() => Response.json({ title: 'Not Found' }, { status: 404 }))
    open()

    expect(await screen.findByText('This Product is not available.')).toBeTruthy()
  })
})
