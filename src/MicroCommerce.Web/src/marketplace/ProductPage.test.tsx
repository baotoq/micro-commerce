import { StrictMode } from 'react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { fireEvent, screen, waitFor } from '@testing-library/react'
import { useAuth } from 'react-oidc-context'
import { MemoryRouter } from 'react-router'
import { App } from '../App'
import { renderWithQueries } from '../test/render'

vi.mock('react-oidc-context', () => ({ useAuth: vi.fn() }))

const signedOut = { isLoading: false, isAuthenticated: false, error: undefined, user: null }
const shop = { id: 's1', shopName: 'Sunny Mugs' }
const card = { id: 'p1', name: 'Stoneware mug', categoryId: 'c1', minPrice: 1000, maxPrice: 1000, available: true, coverImageUrl: null, shop }
const detail = { id: 'p1', name: 'Stoneware mug', description: null, category: { id: 'c1', name: 'Kitchen' }, options: [], variants: [], images: [], shop }

function stubApi() {
  vi.stubGlobal(
    'fetch',
    vi.fn((input: RequestInfo | URL) => {
      const url = String(input)
      const body = url.startsWith('/api/marketplace/products?')
        ? { items: [card], page: 1, pageSize: 20, totalCount: 1 }
        : url === '/api/marketplace/products/p1'
          ? detail
          : url === '/api/marketplace/categories'
            ? []
            : null
      return Promise.resolve(body ? new Response(JSON.stringify(body)) : new Response(null, { status: 204 }))
    }),
  )
}

const posts = () =>
  vi
    .mocked(fetch)
    .mock.calls.filter(([, init]) => init?.method === 'POST')
    .map(([url, init]) => [url, JSON.parse(String(init?.body))])

const open = (path: string) =>
  renderWithQueries(
    <StrictMode>
      <MemoryRouter initialEntries={[path]}>
        <App />
      </MemoryRouter>
    </StrictMode>,
  )

describe('counting views and searches', () => {
  beforeEach(() => {
    vi.mocked(useAuth).mockReturnValue(signedOut as unknown as ReturnType<typeof useAuth>)
    stubApi()
    // The page listens for live offers (022), which jsdom can't do.
    vi.stubGlobal('EventSource', class extends EventTarget { close() {} })
  })
  afterEach(() => {
    vi.unstubAllGlobals()
  })

  it('counts a search, and the view it leads to with its keyword', async () => {
    open('/')
    fireEvent.change(screen.getByRole('searchbox'), { target: { value: ' mug ' } })
    fireEvent.click(screen.getByRole('button', { name: 'Search' }))
    fireEvent.click(await screen.findByRole('link', { name: /Stoneware mug/ }))
    await screen.findByRole('heading', { name: 'Stoneware mug' })

    await waitFor(() =>
      expect(posts()).toEqual([
        ['/api/marketplace/searches', { query: 'mug' }],
        ['/api/marketplace/products/p1/views', { searchQuery: 'mug' }],
      ]),
    )
  })

  it('counts a Product opened directly once, without a keyword', async () => {
    open('/products/p1')
    await screen.findByRole('heading', { name: 'Stoneware mug' })

    await waitFor(() => expect(posts()).toEqual([['/api/marketplace/products/p1/views', {}]]))
  })

  it('waits for the session, so a Merchant is recognised on its own Product', async () => {
    vi.mocked(useAuth).mockReturnValue({ ...signedOut, isLoading: true } as unknown as ReturnType<typeof useAuth>)
    open('/products/p1')
    await screen.findByRole('heading', { name: 'Stoneware mug' })

    expect(posts()).toEqual([])
  })
})
