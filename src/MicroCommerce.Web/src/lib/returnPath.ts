/** The state to sign in with, so that the Account comes back to this page. */
export const returnHere = () => ({ returnTo: window.location.pathname + window.location.search })

/** The page a sign-in started from; undefined unless it is a path on this site. */
export function returnPath(state: unknown): string | undefined {
  const path = (state as { returnTo?: unknown } | null | undefined)?.returnTo
  return typeof path === 'string' && /^\/(?![/\\])/.test(path) ? path : undefined
}
