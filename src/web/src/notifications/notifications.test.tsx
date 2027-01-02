import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { act, fireEvent, screen, waitFor } from '@testing-library/react'
import { useAuth } from 'react-oidc-context'
import { MemoryRouter } from 'react-router'
import { renderWithQueries } from '../test/render'
import { tokenOf } from '../test/token'
import { Bell } from './Bell'
import { NotificationsPage } from './NotificationsPage'
import type { EmailPreference, Notification } from './queries'

vi.mock('react-oidc-context', () => ({ useAuth: vi.fn() }))

const paid: Notification = {
  id: 'n1',
  kind: 'order-paid',
  title: 'Payment received',
  text: 'Your Order of 120,000 is paid. Thank you.',
  link: '/orders/o1',
  createdAt: '2027-01-01T10:00:00Z',
  readAt: null,
}
const json = (body: unknown) => new Response(JSON.stringify(body))
const encoder = new TextEncoder()

/** What the notification service holds, and the live streams that the page opened. */
let items: Notification[]
let preferences: EmailPreference[]
let streams: ReadableStreamDefaultController<Uint8Array>[]
let live: () => Response

function answer(path: string, init?: RequestInit): Response {
  const method = init?.method ?? 'GET'
  if (path === '/api/notifications/live') return live()
  if (path === '/api/notifications/email-preferences') return json({ preferences })
  if (path.startsWith('/api/notifications/email-preferences/') && method === 'PUT') {
    const kind = path.split('/').at(-1)
    const { email } = JSON.parse(init!.body as string) as { email: boolean }
    preferences = preferences.map((p) => (p.kind === kind ? { ...p, email } : p))
    return json({})
  }
  if (method === 'POST') {
    const id = path.split('/').at(-2)
    items = items.map((n) => (path === '/api/notifications/read' || n.id === id ? { ...n, readAt: '2027-01-01T11:00:00Z' } : n))
    return json({})
  }
  if (path.startsWith('/api/notifications?'))
    return json({ items, page: 1, pageSize: 20, totalCount: items.length, unreadCount: items.filter((n) => !n.readAt).length })
  return new Response(null, { status: 404 })
}

const calls = (path: string) => vi.mocked(fetch).mock.calls.filter(([url]) => url === path)

function show(page: 'bell' | 'page') {
  return renderWithQueries(<MemoryRouter>{page === 'bell' ? <Bell /> : <NotificationsPage />}</MemoryRouter>)
}

describe('Notifications', () => {
  beforeEach(() => {
    items = [paid]
    preferences = [
      { kind: 'order-payment-due', label: 'An Order is about to be cancelled', email: true, optional: true },
      { kind: 'order-paid', label: 'An Order is paid', email: true, optional: false },
    ]
    streams = []
    live = () => new Response(new ReadableStream({ start: (stream) => void streams.push(stream) }))
    vi.mocked(useAuth).mockReturnValue({ isAuthenticated: true, user: { access_token: tokenOf() } } as unknown as ReturnType<
      typeof useAuth
    >)
    vi.stubGlobal(
      'fetch',
      vi.fn((input: string, init?: RequestInit) => Promise.resolve(answer(input, init))),
    )
  })
  afterEach(() => {
    vi.useRealTimers()
    vi.unstubAllGlobals()
  })

  it('the bell counts the unread, and opening one marks it as read', async () => {
    show('bell')

    fireEvent.click(await screen.findByRole('button', { name: 'Notifications, 1 unread' }))
    const item = await screen.findByRole('menuitem', { name: /Unread:.*Payment received/ })
    expect(item.getAttribute('href')).toBe('/orders/o1')
    fireEvent.click(item)

    expect(await screen.findByRole('button', { name: 'Notifications' })).toBeTruthy()
    expect(calls('/api/notifications/n1/read')).toHaveLength(1)
  })

  it('a change that the service pushes shows at once, also when it arrives in pieces', async () => {
    items = []
    show('bell')
    await screen.findByRole('button', { name: 'Notifications' })
    const token = calls('/api/notifications/live')[0]![1]!.headers
    expect(token).toEqual({ Authorization: `Bearer ${tokenOf()}` })

    items = [paid]
    act(() => {
      streams[0]!.enqueue(encoder.encode('event: message\ndata: {"chan'))
      streams[0]!.enqueue(encoder.encode('ged": true}\n\n'))
    })

    expect(await screen.findByRole('button', { name: 'Notifications, 1 unread' })).toBeTruthy()
  })

  it('does not read the list again when the service only keeps the connection open', async () => {
    show('bell')
    await screen.findByRole('button', { name: 'Notifications, 1 unread' })

    await act(async () => {
      streams[0]!.enqueue(encoder.encode('event: message\ndata: {"changed":false}\n\n'))
      await Promise.resolve()
    })

    expect(calls('/api/notifications?page=1')).toHaveLength(1)
  })

  it('reconnects when the stream ends', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    show('bell')
    await waitFor(() => expect(streams).toHaveLength(1))

    streams[0]!.close()
    await vi.advanceTimersByTimeAsync(1500)

    await waitFor(() => expect(streams).toHaveLength(2))
  })

  it('stops listening when the page closes', async () => {
    const { unmount } = show('bell')
    await waitFor(() => expect(streams).toHaveLength(1))
    const { signal } = calls('/api/notifications/live')[0]![1]!

    unmount()

    expect(signal!.aborted).toBe(true)
  })

  it('there is no bell where there is no notification service', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    vi.stubGlobal(
      'fetch',
      vi.fn(() => Promise.resolve(new Response(null, { status: 404 }))),
    )
    show('bell')

    await vi.advanceTimersByTimeAsync(60_000)

    expect(screen.queryByRole('button')).toBeNull()
    expect(calls('/api/notifications/live')).toHaveLength(1)
  })

  it('the page marks all as read', async () => {
    show('page')

    fireEvent.click(await screen.findByRole('button', { name: 'Mark all as read' }))

    await waitFor(() => expect(screen.queryByRole('button', { name: 'Mark all as read' })).toBeNull())
    expect(screen.queryByText('Unread:')).toBeNull()
  })

  it('the page says when nothing has happened', async () => {
    items = []
    show('page')

    expect(await screen.findByText(/^Nothing has happened yet/)).toBeTruthy()
  })

  it('an optional email can be turned off, the others cannot', async () => {
    show('page')

    const optional = await screen.findByRole('switch', { name: 'An Order is about to be cancelled' })
    expect(screen.getByRole('switch', { name: /^An Order is paid/ }).getAttribute('aria-disabled')).toBe('true')
    fireEvent.click(optional)

    await waitFor(() => expect(preferences[0]!.email).toBe(false))
    await waitFor(() => expect(optional.getAttribute('aria-checked')).toBe('false'))
  })
})
