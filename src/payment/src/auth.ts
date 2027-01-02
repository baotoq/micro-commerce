import { createRemoteJWKSet, errors, jwtVerify } from 'jose'
import { parseId, type AccountId } from './ids.ts'
import { problems } from './problems.ts'

export type SignedIn = { accountId: AccountId; isAdmin: boolean }

/** Validates the identity provider's access tokens, as every service of the shop does itself. */
export class Auth {
  readonly #authority: string
  readonly #audience: string
  #provider: Promise<{ issuer: string; keys: ReturnType<typeof createRemoteJWKSet> }> | null = null

  constructor({ authority, audience }: { authority: string; audience: string }) {
    this.#authority = authority
    this.#audience = audience
  }

  async signedIn(authorization: string | undefined): Promise<SignedIn> {
    const token = /^bearer +(\S+)$/i.exec(authorization ?? '')?.[1]
    if (!token) throw problems.signIn()
    try {
      const { issuer, keys } = await this.#discover()
      // The algorithm is fixed here and never taken from the token.
      const { payload } = await jwtVerify(token, keys, { issuer, audience: this.#audience, algorithms: ['RS256'], requiredClaims: ['exp'] })
      const accountId = parseId<AccountId>(payload.sub)
      if (!accountId) throw problems.signIn()
      return { accountId, isAdmin: Array.isArray(payload.roles) && payload.roles.includes('admin') }
    } catch (error) {
      throw isTokensFault(error) ? problems.signIn() : error
    }
  }

  async admin(authorization: string | undefined): Promise<SignedIn> {
    const who = await this.signedIn(authorization)
    if (!who.isAdmin) throw problems.adminOnly()
    return who
  }

  /** Asks the provider for its configuration once, or again when that failed. */
  #discover() {
    this.#provider ??= this.#configuration().catch((error: unknown) => {
      this.#provider = null
      throw error
    })
    return this.#provider
  }

  async #configuration() {
    const response = await fetch(`${this.#authority}/.well-known/openid-configuration`, { signal: AbortSignal.timeout(10_000) }).catch(
      () => null,
    )
    if (!response?.ok) throw problems.signInUnsure()
    // The issuer is the address that browsers use, which in a cluster isn't the one that is asked here.
    const { issuer, jwks_uri: keys } = (await response.json()) as { issuer: string; jwks_uri: string }
    return { issuer, keys: createRemoteJWKSet(new URL(keys)) }
  }
}

/** Anything else that jose throws means that the keys couldn't be fetched, so the token can't be judged. */
function isTokensFault(error: unknown): boolean {
  return error instanceof errors.JOSEError && !(error instanceof errors.JWKSTimeout) && error.code !== 'ERR_JOSE_GENERIC'
}
