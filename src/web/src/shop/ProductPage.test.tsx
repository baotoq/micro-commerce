import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { screen, waitFor, within } from '@testing-library/react'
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
  imageIds: [],
}

const open = () =>
  renderWithQueries(
    <MemoryRouter initialEntries={['/products/p1']}>
      <App />
    </MemoryRouter>,
  )

const answer =
  (body: unknown, status = 200) =>
  () =>
    Response.json(body, { status })

/** Whatever isn't given has an empty list. */
const serve = (answers: Record<string, () => Response>) =>
  vi.stubGlobal(
    'fetch',
    vi.fn((input: RequestInfo | URL) => Promise.resolve(answers[String(input)]?.() ?? Response.json([]))),
  )

const price = async () => (await screen.findByText('90,000')).parentElement!.textContent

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
    serve({
      '/api/catalog/shop/products/p1': answer(product),
      '/api/inventory/availability?productIds=p1': answer([{ productId: 'p1', availability }]),
    })
    open()

    await waitFor(async () => expect(await price()).toBe(text))
  })

  it('shows the Product also while nobody knows how many there are', async () => {
    serve({ '/api/catalog/shop/products/p1': answer(product), '/api/inventory/availability?productIds=p1': answer({ title: 'Away' }, 503) })
    open()

    expect(await price()).toBe('90,000')
    expect(screen.getByRole('button', { name: 'Sign in to buy' })).toBeTruthy()
  })

  it('recommends other Products, and says which of them are sold out', async () => {
    const card = (id: string, name: string) => ({ id, name, categoryId: 'c1', price: 50_000, coverImageId: null })
    serve({
      '/api/catalog/shop/products/p1': answer(product),
      '/api/catalog/shop/products/p1/recommendations': answer([card('p2', 'Bowl'), card('p3', 'Plate')]),
      '/api/inventory/availability?productIds=p2&productIds=p3': answer([
        { productId: 'p2', availability: 3 },
        { productId: 'p3', availability: 0 },
      ]),
    })
    open()

    const section = within(await screen.findByRole('region', { name: 'You may also like' }))
    expect((await section.findByText('Sold out')).closest('li')!.textContent).toContain('Plate')
    expect(section.getByRole('link', { name: /Bowl/ }).getAttribute('href')).toBe('/products/p2')
  })

  it('says when the Product is not available', async () => {
    serve({ '/api/catalog/shop/products/p1': answer({ title: 'Not Found' }, 404) })
    open()

    expect(await screen.findByText('This Product is not available.')).toBeTruthy()
  })
})
