import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { fireEvent, screen, waitFor } from '@testing-library/react'
import { CategoryTree } from './CategoryTree'
import { renderWithQueries } from '../test/render'

vi.mock('../session', () => ({ useSession: () => ({ token: 'token-123' }) }))

const calls = () =>
  vi
    .mocked(fetch)
    .mock.calls.filter(([, init]) => init?.method)
    .map(([url, init]) => [init?.method, url, init?.body])

describe('CategoryTree', () => {
  beforeEach(() => {
    const tree = [{ id: 'c1', name: 'Home', children: [] }]
    vi.stubGlobal(
      'fetch',
      vi.fn((_url: string, init?: RequestInit) =>
        Promise.resolve(init?.method ? new Response(null, { status: 204 }) : new Response(JSON.stringify(tree))),
      ),
    )
    renderWithQueries(<CategoryTree />)
  })
  afterEach(() => {
    vi.unstubAllGlobals()
  })

  it.each([
    ['Add top-level Category', '', ['POST', '/api/catalog/admin/categories', '{"name":"Garden","parentId":null}']],
    ['Add a child to Home', '', ['POST', '/api/catalog/admin/categories', '{"name":"Garden","parentId":"c1"}']],
    ['Rename Home', 'Home', ['PUT', '/api/catalog/admin/categories/c1', '{"name":"Garden"}']],
  ])('%s asks for a name in a dialog', async (button, initial, call) => {
    fireEvent.click(await screen.findByRole('button', { name: button }))
    const name = await screen.findByRole<HTMLInputElement>('textbox', { name: 'Category name' })
    expect(name.value).toBe(initial)
    fireEvent.change(name, { target: { value: 'Garden' } })
    fireEvent.click(screen.getByRole('button', { name: 'Save' }))

    await waitFor(() => expect(calls()).toEqual([call]))
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())
  })

  it('deletes only after a confirmation', async () => {
    fireEvent.click(await screen.findByRole('button', { name: 'Delete Home' }))
    fireEvent.click(await screen.findByRole('button', { name: 'Cancel' }))
    await waitFor(() => expect(screen.queryByRole('alertdialog')).toBeNull())
    expect(calls()).toEqual([])

    fireEvent.click(screen.getByRole('button', { name: 'Delete Home' }))
    fireEvent.click(await screen.findByRole('button', { name: 'Delete' }))
    await waitFor(() => expect(calls()).toEqual([['DELETE', '/api/catalog/admin/categories/c1', undefined]]))
  })
})
