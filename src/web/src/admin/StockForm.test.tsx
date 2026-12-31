import { afterEach, describe, expect, it, vi } from 'vitest'
import { fireEvent, screen, waitFor } from '@testing-library/react'
import { renderWithQueries } from '../test/render'
import { StockForm } from './StockForm'

vi.mock('../session', () => ({ useSession: () => ({ token: 'token-1' }) }))

const saves: unknown[] = []

function open(save: () => Response) {
  vi.stubGlobal(
    'fetch',
    vi.fn((url: string, init?: RequestInit) => {
      if (init?.method !== 'PUT') return Promise.resolve(Response.json([{ productId: 'p1', stock: 5, reserved: 2, version: 3 }]))
      saves.push([url, JSON.parse(String(init.body))])
      return Promise.resolve(save())
    }),
  )
  renderWithQueries(<StockForm productId="p1" />)
}

async function change(units: string) {
  const stock = await screen.findByLabelText<HTMLInputElement>('Stock')
  fireEvent.change(stock, { target: { value: units } })
  fireEvent.click(screen.getByRole('button', { name: 'Update stock' }))
  return stock
}

describe('StockForm', () => {
  afterEach(() => {
    saves.length = 0
    vi.unstubAllGlobals()
  })

  it('saves against the version it showed, and then against the one that came back', async () => {
    open(() => Response.json({ productId: 'p1', stock: 8, reserved: 0, version: 4 }))
    expect(await screen.findByText('Unpaid Orders hold 2 of the stock.')).toBeTruthy()

    const stock = await change('8')
    await waitFor(() => expect(screen.queryByText(/^Unpaid Orders/)).toBeNull())
    await waitFor(() => expect(stock.closest('fieldset')!.disabled).toBe(false))
    await change('9')

    await waitFor(() =>
      expect(saves).toEqual([
        ['/api/inventory/admin/stock/p1', { stock: 8, version: 3 }],
        ['/api/inventory/admin/stock/p1', { stock: 9, version: 4 }],
      ]),
    )
  })

  it('says when a sale changed the stock first, and keeps what was typed', async () => {
    open(() => Response.json({ type: 'stock-version-conflict', title: 'The stock changed.' }, { status: 409 }))

    const stock = await change('8')

    expect((await screen.findByRole('alert')).textContent).toContain('The stock changed, by a sale for example.')
    expect(stock.value).toBe('8')
  })
})
