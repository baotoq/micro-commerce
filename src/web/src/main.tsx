import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import { QueryClientProvider } from '@tanstack/react-query'
import { AuthProvider } from 'react-oidc-context'
import { WebStorageStateStore, type User } from 'oidc-client-ts'
import { BrowserRouter } from 'react-router'
import './index.css'
import { Toaster } from '@/components/ui/sonner'
import { App } from './App'
import { createQueryClient } from './lib/queryClient'
import { dropUsedAnswer, returnPath } from './lib/returnPath'
import { startServiceWorker } from './lib/serviceWorker'

// What this browser asked Keycloak for and got no answer to yet.
const signInRequests = new WebStorageStateStore({ store: window.localStorage })

// Authorization code with PKCE against the public micro-commerce-web client; no secret in the browser.
// The AppHost passes the authority and client ID as VITE_ environment variables.
const oidcConfig = {
  authority: import.meta.env.VITE_OIDC_AUTHORITY,
  client_id: import.meta.env.VITE_OIDC_CLIENT_ID,
  redirect_uri: window.location.origin,
  post_logout_redirect_uri: window.location.origin,
  scope: 'openid profile email',
  stateStore: signInRequests,
  // Session storage, never local storage: the session ends with the tab.
  userStore: new WebStorageStateStore({ store: window.sessionStorage }),
  // Drop ?code=…&state=… from the address bar once the sign-in callback is handled, and go back to
  // the page that asked for the sign-in, if one did. The popstate event tells the router.
  onSigninCallback: (user: User | undefined) => {
    window.history.replaceState({}, document.title, returnPath(user?.state) ?? window.location.pathname)
    window.dispatchEvent(new PopStateEvent('popstate'))
  },
}

// Before the first render, so that the first API calls are traced too. The page works without it.
if (import.meta.env.VITE_TELEMETRY === 'true') {
  try {
    const { startTelemetry } = await import('./lib/telemetry')
    startTelemetry()
  } catch (error) {
    console.warn('Telemetry could not start', error)
  }
}

startServiceWorker()

// Before the first render, because AuthProvider reads the answer in the address at once.
await dropUsedAnswer(signInRequests)

const queryClient = createQueryClient()

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <AuthProvider {...oidcConfig}>
      <QueryClientProvider client={queryClient}>
        <BrowserRouter>
          <App />
          {/* On a phone, above the tab bar. */}
          <Toaster mobileOffset={{ bottom: 'calc(5rem + env(safe-area-inset-bottom))' }} />
        </BrowserRouter>
      </QueryClientProvider>
    </AuthProvider>
  </StrictMode>,
)
