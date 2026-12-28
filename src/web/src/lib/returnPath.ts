import { hasAuthParams } from 'react-oidc-context'

/** The state to sign in with, so that the Account comes back to this page. */
export function returnHere() {
  const { pathname, search } = window.location
  // A sign-in that failed leaves Keycloak's answer in the address. Coming back to it would read that answer again.
  return { returnTo: hasAuthParams() ? pathname : pathname + search }
}

/** The page a sign-in started from; undefined unless it is a path on this site. */
export function returnPath(state: unknown): string | undefined {
  const path = (state as { returnTo?: unknown } | null | undefined)?.returnTo
  return typeof path === 'string' && /^\/(?![/\\])/.test(path) ? path : undefined
}
