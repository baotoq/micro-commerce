import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { fireEvent, screen, waitFor } from '@testing-library/react'
import { BrowserRouter } from 'react-router'
import { renderWithQueries } from '../test/render'
import { Home } from './Home'

/** A shop with two pages of one Product each. Its name says what was asked for. */
function answer(input: RequestInfo | URL) {
  const { pathname, searchParams } = new URL(String(input), 'http://localhost')
  if (pathname === '/api/catalog/shop/categories') return Response.json([{ id: 'c1', name: 'Kitchen', children: [] }])
  if (pathname !== '/api/catalog/shop/products') return Response.json([])
  const page = Number(searchParams.get('page'))
  const name = `${searchParams.get('query') ?? 'anything'} in ${searchParams.get('categoryId') ?? 'all'}, page ${page}`
  const items = page > 2 ? [] : [{ id: name, name, categoryId: 'c1', price: 90_000, coverImageId: null }]
  return Response.json({ items, page, pageSize: 1, totalCount: 2 })
}

function open(address: string) {
  window.history.replaceState({}, '', address)
  renderWithQueries(
    <BrowserRouter>
      <Home />
    </BrowserRouter>,
  )
}

const searchBox = () => screen.getByRole<HTMLInputElement>('searchbox', { name: 'Search Products' })
const category = () => screen.getByRole<HTMLSelectElement>('combobox', { name: 'Category' })
const press = (name: string) => fireEvent.click(screen.getByRole('button', { name }))

function search(text: string) {
  fireEvent.change(searchBox(), { target: { value: text } })
  press('Search')
}

describe('Home', () => {
  beforeEach(() => {
    vi.stubGlobal(
      'fetch',
      vi.fn((input: RequestInfo | URL) => Promise.resolve(answer(input))),
    )
  })
  afterEach(() => {
    window.history.replaceState({}, '', '/')
    vi.unstubAllGlobals()
  })

  it('keeps what is shown in the address, so that Back returns to it', async () => {
    open('/')
    await screen.findByRole('option', { name: 'Kitchen' })

    fireEvent.change(category(), { target: { value: 'c1' } })
    await screen.findByText('anything in c1, page 1')
    search(' mug ')
    await screen.findByText('mug in c1, page 1')
    press('Next')
    await screen.findByText('mug in c1, page 2')
    expect(window.location.search).toBe('?query=mug&categoryId=c1&page=2')
    search('bowl')
    await screen.findByText('bowl in c1, page 1')
    expect(window.location.search).toBe('?query=bowl&categoryId=c1')

    window.history.back()

    expect(await screen.findByText('mug in c1, page 2')).toBeTruthy()
    expect(searchBox().value).toBe('mug')
  })

  it('shows the same from a link', async () => {
    open('/?query=mug&categoryId=c1&page=2')

    expect(await screen.findByText('mug in c1, page 2')).toBeTruthy()
    expect(searchBox().value).toBe('mug')
    await waitFor(() => expect(category().value).toBe('c1'))
  })

  it('leads back from a page that is no longer there', async () => {
    open('/?page=9')

    expect(await screen.findByText('Page 9 of 2')).toBeTruthy()
    expect(screen.getByText('No Products found.')).toBeTruthy()
    press('Previous')
    expect(await screen.findByText('anything in all, page 2')).toBeTruthy()
  })

  it.each(['0', '-1', 'x', ''])('opens the first page for ?page=%s', async (page) => {
    open(`/?page=${page}`)

    expect(await screen.findByText('anything in all, page 1')).toBeTruthy()
  })

  it('needs one step back, also when the same was searched twice', async () => {
    open('/')
    search('mug')
    await screen.findByText('mug in all, page 1')
    const steps = window.history.length

    search('mug')

    expect(window.history).toHaveLength(steps)
  })
})
