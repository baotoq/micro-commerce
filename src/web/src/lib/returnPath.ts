import type { StateStore } from 'oidc-client-ts'
import { hasAuthParams } from 'react-oidc-context'

/** The state to sign in with, so that the Account comes back to this page. */
export function returnHere() {
  const { pathname, search } = window.location
  // A sign-in that failed leaves Keycloak's answer in the address. Coming back to it would read that answer again.
  return { returnTo: hasAuthParams() ? pathname : pathname + search }
}

/**
 * Takes an answer of Keycloak out of the address if no sign-in waits for it. Going Back after signing in leads through
 * Keycloak, which answers the same request again, and the first answer has used that request up.
 */
export async function dropUsedAnswer(requests: StateStore) {
  const state = new URLSearchParams(window.location.search).get('state')
  if (!state || !hasAuthParams() || (await requests.get(state))) return
  window.history.replaceState({}, '', window.location.pathname)
}

/** The page a sign-in started from; undefined unless it is a path on this site. */
export function returnPath(state: unknown): string | undefined {
  const path = (state as { returnTo?: unknown } | null | undefined)?.returnTo
  return typeof path === 'string' && /^\/(?![/\\])/.test(path) ? path : undefined
}
