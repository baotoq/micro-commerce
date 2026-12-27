import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { fireEvent, screen, within } from '@testing-library/react'
import { useAuth } from 'react-oidc-context'
import { MemoryRouter } from 'react-router'
import { renderWithQueries } from '../test/render'
import type { Voucher } from './types'
import { Vouchers } from './Vouchers'

vi.mock('react-oidc-context', () => ({ useAuth: vi.fn() }))

const voucher: Voucher = {
  id: 'v1', status: 'Running', code: 'TET2027', discountAmount: null, discountPercent: 10, discountLimit: 50_000, minimumSpend: 200_000,
  startsAt: '2026-12-27T09:00:07Z', endsAt: '2027-01-27T09:00:07Z', totalUses: 100, usesPerAccount: 1, used: 3, version: 2,
}

function serve(vouchers: Voucher[], save: { status: number; body: unknown } = { status: 200, body: {} }) {
  const calls: { key: string; body: unknown }[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn((input: RequestInfo | URL, init?: RequestInit) => {
      const method = init?.method ?? 'GET'
      if (method !== 'GET') calls.push({ key: `${method} ${String(input)}`, body: init?.body ? JSON.parse(String(init.body)) : undefined })
      const reply = method === 'GET' ? { status: 200, body: { items: vouchers, page: 1, pageSize: 100, totalCount: vouchers.length } } : save
      return Promise.resolve(new Response(JSON.stringify(reply.body), { status: reply.status }))
    }),
  )
  renderWithQueries(
    <MemoryRouter>
      <Vouchers />
    </MemoryRouter>,
  )
  return calls
}

const fill = (values: Record<string, string>) => {
  for (const [label, value] of Object.entries(values)) fireEvent.change(screen.getByLabelText(label), { target: { value } })
}

describe('Vouchers in the Merchant Centre', () => {
  beforeEach(() =>
    vi.mocked(useAuth).mockReturnValue({ isAuthenticated: true, user: { access_token: 'token' } } as unknown as ReturnType<typeof useAuth>),
  )
  afterEach(() => vi.unstubAllGlobals())

  it('creates one that takes off an amount', async () => {
    const calls = serve([])
    await screen.findByText('You have no Vouchers yet.')

    fill({ Code: 'MINUS10', 'Discount type': 'amount' })
    fill({ 'Amount off': '10000', Ends: '2030-01-01T10:00', 'Total uses': '5' })
    fireEvent.click(screen.getByRole('button', { name: 'Create Voucher' }))

    await vi.waitFor(() => expect(calls).toHaveLength(1))
    expect(calls[0]).toMatchObject({
      key: 'POST /api/merchant/vouchers',
      body: {
        code: 'MINUS10', discountAmount: 10_000, discountPercent: null, discountLimit: null, minimumSpend: null,
        endsAt: new Date('2030-01-01T10:00').toISOString(), totalUses: 5, usesPerAccount: 1,
      },
    })
  })

  it('only opens the end and the total uses of a used one, and sends the rest back unchanged', async () => {
    const calls = serve([voucher])
    const item = await screen.findByRole('listitem', { name: 'Voucher TET2027' })
    expect(within(item).getByText('10% off, at most 50,000 · minimum spend 200,000')).toBeTruthy()
    expect(within(item).getByText('3 of 100 used · 1 per Account')).toBeTruthy()

    fireEvent.click(within(item).getByRole('button', { name: 'Change' }))
    const open = screen.getAllByLabelText<HTMLInputElement>(/.+/, { selector: 'input, select' }).filter((i) => !i.disabled)
    expect(open.map((i) => i.labels![0]!.textContent)).toEqual(['Ends', 'Total uses'])
    fill({ 'Total uses': '200' })
    fireEvent.click(screen.getByRole('button', { name: 'Save Voucher' }))

    await vi.waitFor(() => expect(calls).toHaveLength(1))
    const { id, status, used, ...terms } = voucher
    expect(calls[0]).toEqual({ key: 'PUT /api/merchant/vouchers/v1', body: { ...terms, totalUses: 200 } })
  })

  it('explains a taken code', async () => {
    serve([], { status: 409, body: { type: 'voucher-code-taken', title: 'Taken.' } })
    fill({ Code: 'TET2027', 'Percent off': '10', Ends: '2030-01-01T10:00', 'Total uses': '5' })
    fireEvent.click(screen.getByRole('button', { name: 'Create Voucher' }))

    expect((await screen.findByRole('alert')).textContent).toBe('Another of your Vouchers has that code. Choose another one.')
  })

  it('asks before it ends one', async () => {
    const calls = serve([voucher])
    fireEvent.click(await screen.findByRole('button', { name: 'End now' }))
    expect(calls).toHaveLength(0)
    fireEvent.click(await screen.findByRole('button', { name: 'End Voucher' }))

    await vi.waitFor(() => expect(calls).toEqual([{ key: 'POST /api/merchant/vouchers/v1/end', body: undefined }]))
  })
})
