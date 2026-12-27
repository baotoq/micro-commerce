import { afterEach, describe, expect, it, vi } from 'vitest'
import { fireEvent, screen, within } from '@testing-library/react'
import { MemoryRouter } from 'react-router'
import { useSession } from '../session'
import { TrafficOverview } from './TrafficOverview'
import { renderWithQueries } from '../test/render'

vi.mock('../session', () => ({ useSession: vi.fn() }))

const traffic = {
  from: '2026-12-20',
  to: '2026-12-26',
  totalViews: 6,
  previousTotalViews: 4,
  viewsByDay: ['20', '21', '22', '23', '24', '25', '26'].map((d, i) => ({ date: `2026-12-${d}`, views: i === 6 ? 5 : i === 0 ? 1 : 0 })),
  topProducts: [{ productId: 'p1', name: 'Stoneware mug', views: 6 }],
  topKeywords: [{ keyword: 'cốc gốm', searches: 9, viewsOfYourProducts: 2 }],
}

function open(...responses: Response[]) {
  vi.mocked(useSession).mockReturnValue({ token: 'token-1', me: null, meError: null })
  const fetchMock = vi.fn<typeof fetch>()
  for (const response of responses) fetchMock.mockResolvedValueOnce(response)
  vi.stubGlobal('fetch', fetchMock)
  renderWithQueries(
    <MemoryRouter>
      <TrafficOverview />
    </MemoryRouter>,
  )
}

const ok = (body: unknown) => new Response(JSON.stringify(body))

describe('TrafficOverview', () => {
  afterEach(() => {
    vi.unstubAllGlobals()
  })

  it('shows the total, the change, every day, Products and keywords', async () => {
    open(ok(traffic))

    expect(await screen.findByText(/\+50%: 4 in the 7 days before/)).toBeTruthy()
    const chart = within(screen.getByRole('group', { name: 'Product views by day' }))
    expect(chart.getAllByRole('img')).toHaveLength(7)
    expect(chart.getByRole('img', { name: '21 Dec: 0 views' })).toBeTruthy()
    expect(chart.getByRole('img', { name: '26 Dec: 5 views' })).toBeTruthy()
    expect(screen.getByRole('link', { name: 'Stoneware mug' }).getAttribute('href')).toBe('/merchant/products/p1')
    expect(screen.getByRole('row', { name: 'cốc gốm 9 2' })).toBeTruthy()
  })

  it('asks for the chosen period', async () => {
    open(ok(traffic), ok(traffic))
    await screen.findByText('Views by day')

    fireEvent.change(screen.getByRole('combobox', { name: 'Period' }), { target: { value: '90' } })

    await vi.waitFor(() => expect(vi.mocked(fetch).mock.calls.map(([url]) => url)).toEqual(['/api/merchant/traffic?days=30', '/api/merchant/traffic?days=90']))
  })

  it('says so when the figures are unavailable, and recovers on Refresh', async () => {
    open(new Response(JSON.stringify({ title: "Traffic figures aren't available right now." }), { status: 503 }), ok(traffic))
    expect((await screen.findByRole('alert')).textContent).toContain("aren't available")

    fireEvent.click(await screen.findByRole('button', { name: 'Refresh' }))

    expect(await screen.findByText('Stoneware mug')).toBeTruthy()
  })
})
