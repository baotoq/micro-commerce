import { useEffect, useState } from 'react'
import { useAuth } from 'react-oidc-context'
import { Link } from 'react-router'
import { CartCountProvider, useCartCount } from './buying/cartCount'
import { AppRoutes } from './router'
import { SessionProvider, useSession } from './session'

type ApiStatus = 'checking' | 'reachable' | 'unreachable'

function useApiStatus(): ApiStatus {
  const [status, setStatus] = useState<ApiStatus>('checking')

  useEffect(() => {
    let cancelled = false
    fetch('/health')
      .then((response) => !cancelled && setStatus(response.ok ? 'reachable' : 'unreachable'))
      .catch(() => !cancelled && setStatus('unreachable'))
    return () => {
      cancelled = true
    }
  }, [])

  return status
}

function Account() {
  const auth = useAuth()
  const { me, meError } = useSession()
  const { count } = useCartCount()
  // Read on load, before the sign-in callback clears the query string. Keycloak adds it when an action it was
  // asked for (kc_action below) ends: "success", "cancelled" or "error".
  const [passkeyAdded] = useState(() => new URLSearchParams(window.location.search).get('kc_action_status') === 'success')

  if (auth.isLoading) return <p>Checking your session…</p>

  if (auth.error) {
    // Usually Keycloak is still starting (spec edge case): let the Account try again.
    return (
      <div>
        <p role="alert">Sign-in isn't available yet. The identity provider may still be starting.</p>
        <button onClick={() => void auth.signinRedirect()}>Try again</button>
      </div>
    )
  }

  if (!auth.isAuthenticated) {
    return <button onClick={() => void auth.signinRedirect()}>Sign in</button>
  }

  return (
    <div>
      {meError && <p role="alert">Couldn't load your Account: {meError}</p>}
      {me && (
        <>
          <dl>
            <dt>Signed in as</dt>
            <dd>{me.displayName}</dd>
            <dt>Account ID</dt>
            <dd>{me.accountId}</dd>
          </dl>
          <p>Platform Operator: {me.isPlatformOperator ? 'yes' : 'no'}</p>
          <nav>
            <Link to="/cart">Cart{count !== null && ` (${count})`}</Link> · <Link to="/checkouts">Checkouts</Link> ·{' '}
            {me.merchant ? <Link to="/merchant">Merchant Centre</Link> : <Link to="/open-shop">Open your Shop</Link>}
            {me.isPlatformOperator && (
              <>
                {' · '}
                <Link to="/ops">Platform operations</Link>
              </>
            )}
          </nav>
        </>
      )}
      {passkeyAdded && <p role="status">Passkey added. You can use it the next time you sign in.</p>}
      {/* Keycloak registers the passkey on its own page, then returns here. The web app never sees it. */}
      <button onClick={() => void auth.signinRedirect({ extraQueryParams: { kc_action: 'webauthn-register-passwordless' } })}>
        Add a passkey
      </button>
      <button onClick={() => void auth.signoutRedirect()}>Sign out</button>
    </div>
  )
}

export function App() {
  const apiStatus = useApiStatus()

  return (
    <SessionProvider>
      <CartCountProvider>
        <header>
          <h1>
            <Link to="/">MicroCommerce</Link>
          </h1>
          <p>API: {apiStatus}</p>
          <Account />
        </header>
        <main>
          <AppRoutes />
        </main>
      </CartCountProvider>
    </SessionProvider>
  )
}
