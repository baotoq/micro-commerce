import { queryOptions, useQuery } from '@tanstack/react-query'
import { useAuth } from 'react-oidc-context'
import { getMe, type Me } from './api'

type Session = {
  /** The access token while signed in. */
  token: string | undefined
  /** The signed-in Account from GET /api/me, once loaded. */
  me: Me | null
  meError: string | null
}

/**
 * The signed-in Account. No query key names the Account or its token: signing in and out both leave the page
 * for Keycloak, so the cache never outlives one Account.
 */
export const meQuery = (token: string | undefined) =>
  queryOptions({ queryKey: ['me'], queryFn: () => getMe(token!), enabled: token !== undefined })

export function useSession(): Session {
  const auth = useAuth()
  const token = auth.isAuthenticated ? auth.user?.access_token : undefined
  const { data, error } = useQuery(meQuery(token))
  return { token, me: (token && data) || null, meError: (token && error?.message) || null }
}
