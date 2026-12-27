import { afterEach, describe, expect, it, vi } from 'vitest'
import { act, screen } from '@testing-library/react'
import { useAuth } from 'react-oidc-context'
import { MemoryRouter, Route, Routes } from 'react-router'
import { ProductPage } from './ProductPage'
import type { MarketplaceVariant, ProductDetail } from './types'
import { renderWithQueries } from '../test/render'

vi.mock('react-oidc-context', () => ({ useAuth: vi.fn() }))

class FakeEventSource extends EventTarget {
  static last: FakeEventSource
  readonly url: string
  closed = false

  constructor(url: string) {
    super()
    this.url = url
    FakeEventSource.last = this
  }

  close() {
    this.closed = true
  }

  send(serverTime: number, variant: MarketplaceVariant) {
    act(() => {
      this.dispatchEvent(new MessageEvent('offers', { data: JSON.stringify({ serverTime: new Date(serverTime).toISOString(), variants: [variant] }) }))
    })
  }
}

const normal: MarketplaceVariant = { id: 'v1', optionValues: [], price: 100_000, availability: 50, flashSale: null }
const product: ProductDetail = {
  id: 'p1',
  name: 'Mug',
  description: null,
  category: { id: 'c', name: 'Kitchen' },
  options: [],
  images: [],
  variants: [normal],
  shop: { id: 's1', shopName: 'Sunny Mugs' },
  serverTime: new Date().toISOString(),
}

/** Matches the paragraph as a whole: the price inside it has its own element. */
const offer = (text: string) => (_: string, element: Element | null) => element?.tagName === 'P' && element.textContent === text

describe('a Flash Sale on the Product page', () => {
  afterEach(() => {
    vi.unstubAllGlobals()
  })

  it('starts, counts down by the server clock, sells and ends live', async () => {
    vi.mocked(useAuth).mockReturnValue({ isAuthenticated: false } as unknown as ReturnType<typeof useAuth>)
    vi.stubGlobal('EventSource', FakeEventSource)
    vi.stubGlobal(
      'fetch',
      vi.fn(() => Promise.resolve(new Response(JSON.stringify(product)))),
    )
    const { unmount } = renderWithQueries(
      <MemoryRouter initialEntries={['/products/p1']}>
        <Routes>
          <Route path="/products/:id" element={<ProductPage />} />
        </Routes>
      </MemoryRouter>,
    )
    expect(await screen.findByText(offer('100,000 · 50 available'), {}, { timeout: 4000 })).toBeTruthy()
    const source = FakeEventSource.last
    expect(source.url).toBe('/api/marketplace/products/p1/live')

    // This computer's clock is an hour behind.
    const server = Date.now() + 3_600_000
    const onSale = (remaining: number): MarketplaceVariant => ({
      ...normal,
      price: 60_000,
      flashSale: { normalPrice: 100_000, remaining, endsAt: new Date(server + 90_000).toISOString() },
    })
    source.send(server, onSale(10))
    expect(screen.getByText(offer('60,000 · 50 available'))).toBeTruthy()
    expect(screen.getByText(/10 left · ends in 1:(30|2\d)/)).toBeTruthy()

    source.send(server, onSale(3))
    expect(screen.getByText(/3 left/)).toBeTruthy()

    source.send(server, normal)
    expect(screen.queryByText(/Flash Sale/)).toBeNull()
    expect(screen.getByText(offer('100,000 · 50 available'))).toBeTruthy()

    unmount()
    expect(source.closed).toBe(true)
  })
})
