import { useEffect } from 'react'
import { ErrorResponse } from 'oidc-client-ts'
import { useAuth } from 'react-oidc-context'
import { renewTokenWith } from './api'

export type Me = { accountId: string; displayName: string; isAdmin: boolean }

type Session = {
  /** The access token while signed in. */
  token: string | undefined
  /** The signed-in Account. */
  me: Me | null
  /** The session ended while the page was open, such as during a long sleep of the computer. */
  ended: boolean
}

/** What the page needs of Keycloak's access token. Each service checks the token itself, so changing it here opens nothing. */
type AccessToken = { sub: string; name?: string; preferred_username?: string; roles?: string[] }

function claimsOf(token: string): AccessToken {
  // The middle part is base64url, of UTF-8.
  const base64 = token.split('.')[1]!.replaceAll('-', '+').replaceAll('_', '/')
  const bytes = Uint8Array.from(atob(base64), (c) => c.codePointAt(0)!)
  return JSON.parse(new TextDecoder().decode(bytes)) as AccessToken
}

function readMe(token: string): Me {
  const { sub, name, preferred_username, roles } = claimsOf(token)
  return { accountId: sub, displayName: name ?? preferred_username ?? 'Account', isAdmin: roles?.includes('admin') ?? false }
}

/** The signed-in Account. Its token says who it is, so no service has to be asked. */
export function useSession(): Session {
  const auth = useAuth()
  // invalid_grant is Keycloak's refusal to renew the token of a session that is over. Any other error may pass. The
  // library counts the Account as signed in after both.
  const reason = auth.error?.innerError
  const ended = reason instanceof ErrorResponse && reason.error === 'invalid_grant'
  const token = auth.isAuthenticated && !ended ? auth.user?.access_token : undefined
  return { token, me: token ? readMe(token) : null, ended }
}

/** Lets the API calls renew an access token that a service refused. If that fails, the page learns why from useAuth. */
export function useTokenRenewal() {
  const { signinSilent } = useAuth()
  useEffect(() => renewTokenWith(async () => (await signinSilent())?.access_token), [signinSilent])
}
