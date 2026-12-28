import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { screen } from '@testing-library/react'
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
  price: 90_000,
  availability: 5,
  imageIds: [],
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
    vi.fn((input: RequestInfo | URL) => Promise.resolve(String(input) === '/api/shop/products/p1' ? response() : Response.json([]))),
  )

describe('ProductPage', () => {
  beforeEach(() => {
    vi.mocked(useAuth).mockReturnValue({ isLoading: false, isAuthenticated: false, user: null } as unknown as ReturnType<typeof useAuth>)
  })
  afterEach(() => {
    vi.unstubAllGlobals()
  })

  it.each([
    [5, '90,000 · 5 available'],
    [0, '90,000 · Sold out'],
  ])('shows the price and an Availability of %i', async (availability, text) => {
    serve(() => Response.json({ ...product, availability }))
    open()

    expect((await screen.findByText('90,000')).parentElement!.textContent).toBe(text)
  })

  it('says when the Product is not available', async () => {
    serve(() => Response.json({ title: 'Not Found' }, { status: 404 }))
    open()

    expect(await screen.findByText('This Product is not available.')).toBeTruthy()
  })
})
