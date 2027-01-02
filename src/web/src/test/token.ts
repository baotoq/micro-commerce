/** Base64url of UTF-8, without padding. */
const encode = (value: unknown) =>
  btoa(String.fromCodePoint(...new TextEncoder().encode(JSON.stringify(value))))
    .replaceAll('+', '-')
    .replaceAll('/', '_')
    .replaceAll('=', '')

/** An access token as Keycloak makes them, but unsigned: the page only reads it. */
export const tokenOf = (claims: Record<string, unknown> = {}) =>
  `${encode({ alg: 'none' })}.${encode({ sub: '6f0c4f3e-2b1a-4d6e-9a51-0c8e1d7b2a10', name: 'Bea Buyer', roles: [], ...claims })}.`
