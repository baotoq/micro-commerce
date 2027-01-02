import { afterEach, describe, expect, it, vi } from 'vitest'
import { act, fireEvent, screen, waitFor } from '@testing-library/react'
import { MemoryRouter, Route, Routes } from 'react-router'
import { renderWithQueries } from '../test/render'
import { ProductForm } from './ProductForm'
import type { AdminProduct } from './types'

vi.mock('../session', () => ({ useSession: () => ({ token: 'token-1' }) }))

const product: AdminProduct = {
  id: 'p1',
  name: 'Mug',
  description: null,
  categoryId: 'c1',
  status: 'Draft',
  price: 1000,
  imageIds: [],
  createdAt: '2026-12-27T00:00:00Z',
  version: 1,
}

describe('ProductForm', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('never replaces edits with a newer version from elsewhere, and saves against the one it opened', async () => {
    let onServer = product
    vi.stubGlobal(
      'fetch',
      vi.fn((url: string, init?: RequestInit) => {
        if (url === '/api/catalog/shop/categories') return Promise.resolve(new Response('[]'))
        if (url.startsWith('/api/inventory/admin/stock'))
          return Promise.resolve(Response.json([{ productId: 'p1', stock: 5, reserved: 0, version: 1 }]))
        if (init?.method === 'PUT') onServer = { ...product, name: 'Big mug', version: 2 }
        return Promise.resolve(new Response(JSON.stringify(onServer)))
      }),
    )
    const saves = () =>
      vi
        .mocked(fetch)
        .mock.calls.filter(([, init]) => init?.method === 'PUT')
        .map(([, init]) => JSON.parse(String(init!.body)))
    renderWithQueries(
      <MemoryRouter initialEntries={['/admin/products/p1']}>
        <Routes>
          <Route path="/admin/products/:id" element={<ProductForm />} />
        </Routes>
      </MemoryRouter>,
    )
    const name = await screen.findByLabelText<HTMLInputElement>('Name')
    fireEvent.change(name, { target: { value: 'Big mug' } })

    onServer = { ...product, name: 'Changed elsewhere', version: 7 }
    // Coming back to the tab reads stale data again.
    await act(async () => {
      window.dispatchEvent(new Event('visibilitychange'))
      await new Promise((resolve) => setTimeout(resolve, 20))
    })
    expect(name.value).toBe('Big mug')

    fireEvent.submit(name.closest('form')!)
    await screen.findByRole('heading', { name: 'Edit Big mug' })
    expect(saves()).toEqual([{ name: 'Big mug', description: null, categoryId: 'c1', price: 1000, version: 1 }])

    await waitFor(() => expect(name.closest('fieldset')!.disabled).toBe(false))
    fireEvent.submit(name.closest('form')!)
    await waitFor(() => expect(saves()[1]).toMatchObject({ version: 2 }))
  })
})
