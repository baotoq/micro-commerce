import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { fireEvent, screen } from '@testing-library/react'
import { ErrorResponse } from 'oidc-client-ts'
import { useAuth } from 'react-oidc-context'
import { BrowserRouter, MemoryRouter } from 'react-router'
import { App } from './App'
import { renderWithQueries } from './test/render'
import { tokenOf } from './test/token'

vi.mock('react-oidc-context', async (original) => ({ ...(await original<object>()), useAuth: vi.fn() }))

type Auth = ReturnType<typeof useAuth>

const signedOut = {
  isLoading: false,
  isAuthenticated: false,
  error: undefined,
  user: null,
  signinRedirect: vi.fn(),
  signoutRedirect: vi.fn(),
}
const signedIn = { ...signedOut, isAuthenticated: true, user: { access_token: tokenOf() } }
/** The library keeps the Account signed in when its token can't be renewed. */
const notRenewed = (innerError: Error) => ({ ...signedIn, error: { source: 'renewSilent', innerError } })

function respond(routes: Record<string, () => Response | Promise<Response>>) {
  vi.stubGlobal(
    'fetch',
    vi.fn((input: RequestInfo | URL) => {
      const handler = routes[String(input)]
      return handler ? Promise.resolve(handler()) : Promise.reject(new TypeError('Failed to fetch'))
    }),
  )
}

const ok = (body: unknown) => new Response(JSON.stringify(body), { status: 200 })

function openAt(address: string) {
  window.history.replaceState({}, '', address)
  renderWithQueries(
    <BrowserRouter>
      <App />
    </BrowserRouter>,
  )
}

describe('App', () => {
  beforeEach(() => vi.mocked(useAuth).mockReset())
  afterEach(() => {
    window.history.replaceState({}, '', '/')
    vi.unstubAllGlobals()
  })

  it('offers Sign in when signed out', async () => {
    vi.mocked(useAuth).mockReturnValue(signedOut as unknown as Auth)
    respond({})

    renderWithQueries(
      <MemoryRouter>
        <App />
      </MemoryRouter>,
    )

    expect(await screen.findByRole('button', { name: 'Sign in' })).toBeTruthy()
  })

  it('shows the signed-in Account from its token', async () => {
    vi.mocked(useAuth).mockReturnValue(signedIn as unknown as Auth)
    respond({
      '/api/cart': () => ok({ lines: [{}, {}], itemsTotal: 0, shippingFee: 0, total: 0 }),
    })

    renderWithQueries(
      <MemoryRouter>
        <App />
      </MemoryRouter>,
    )

    expect(await screen.findByText('Bea Buyer')).toBeTruthy()
    expect(await screen.findByRole('link', { name: 'Cart (2)' })).toBeTruthy()
    expect(screen.queryByRole('link', { name: 'Admin' })).toBeNull()
    fireEvent.click(screen.getByRole('button', { name: 'Bea Buyer' }))
    expect(await screen.findByText('6f0c4f3e-2b1a-4d6e-9a51-0c8e1d7b2a10')).toBeTruthy()
    expect(screen.getByRole('menuitem', { name: 'Sign out' })).toBeTruthy()
    const cartCall = vi.mocked(fetch).mock.calls.find(([url]) => url === '/api/cart')
    expect(cartCall?.[1]?.headers).toEqual({ Authorization: `Bearer ${tokenOf()}` })
  })

  it('links to the Admin area for an Admin', async () => {
    vi.mocked(useAuth).mockReturnValue({
      ...signedIn,
      user: { access_token: tokenOf({ name: 'Đỗ Ánh Dương', roles: ['admin'] }) },
    } as unknown as Auth)
    respond({})

    renderWithQueries(
      <MemoryRouter>
        <App />
      </MemoryRouter>,
    )

    expect(await screen.findByRole('link', { name: 'Admin' })).toBeTruthy()
    expect(screen.getByRole('button', { name: 'Đỗ Ánh Dương' })).toBeTruthy()
  })

  it('sends the Account to Keycloak to add a passkey, and back to this page', async () => {
    const signinRedirect = vi.fn()
    vi.mocked(useAuth).mockReturnValue({ ...signedIn, signinRedirect } as unknown as Auth)
    respond({})

    openAt('/orders')
    fireEvent.click(await screen.findByRole('button', { name: 'Bea Buyer' }))
    fireEvent.click(await screen.findByRole('menuitem', { name: 'Add a passkey' }))

    expect(signinRedirect).toHaveBeenCalledWith({
      state: { returnTo: '/orders' },
      extraQueryParams: { kc_action: 'webauthn-register-passwordless' },
    })
  })

  it('comes back to the page that a visitor signed in from', async () => {
    const signinRedirect = vi.fn()
    vi.mocked(useAuth).mockReturnValue({ ...signedOut, signinRedirect } as unknown as Auth)
    respond({})

    openAt('/orders/1')
    fireEvent.click(await screen.findByRole('button', { name: 'Sign in' }))

    expect(signinRedirect).toHaveBeenCalledWith({ state: { returnTo: '/orders/1' } })
  })

  it('asks the Account to sign in again once its session has ended', async () => {
    const signinRedirect = vi.fn()
    vi.mocked(useAuth).mockReturnValue({ ...notRenewed(new ErrorResponse({ error: 'invalid_grant' })), signinRedirect } as unknown as Auth)
    respond({})

    openAt('/cart')

    expect((await screen.findByRole('alert')).textContent).toBe('Your session has ended. Sign in again to continue.')
    expect(screen.getByText('Sign in to see your Cart.')).toBeTruthy()
    fireEvent.click(screen.getByRole('button', { name: 'Sign in' }))
    expect(signinRedirect).toHaveBeenCalledWith({ state: { returnTo: '/cart' } })
  })

  it('keeps the page while Keycloak is away, and lets the Account try again', async () => {
    const signinRedirect = vi.fn()
    vi.mocked(useAuth).mockReturnValue({ ...notRenewed(new TypeError('Failed to fetch')), signinRedirect } as unknown as Auth)
    respond({ '/api/cart': () => ok({ lines: [], itemsTotal: 0, shippingFee: 0, total: 0 }) })

    openAt('/cart')

    expect((await screen.findByRole('alert')).textContent).toBe("Sign-in isn't available yet. The identity provider may still be starting.")
    expect(await screen.findByText(/^Your Cart is empty/)).toBeTruthy()
    fireEvent.click(screen.getByRole('button', { name: 'Try again' }))
    expect(signinRedirect).toHaveBeenCalledWith({ state: { returnTo: '/cart' } })
  })

  it.each([
    ['success', true],
    ['cancelled', false],
  ])('after Keycloak returns with %s, says the passkey was added: %s', async (status, shown) => {
    window.history.replaceState({}, '', `/?kc_action_status=${status}`)
    vi.mocked(useAuth).mockReturnValue(signedIn as unknown as Auth)
    respond({})

    renderWithQueries(
      <MemoryRouter>
        <App />
      </MemoryRouter>,
    )

    expect(await screen.findByRole('button', { name: 'Bea Buyer' })).toBeTruthy()
    expect(screen.queryByText(/^Passkey added/) !== null).toBe(shown)
  })
})
