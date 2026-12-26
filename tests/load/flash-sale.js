// Buyers race for a Flash Sale while a crowd reloads the Product page (022 SC-002).
//
// The setup creates its own Merchant, Product, Flash Sale and Buyers, so only run it against a
// Marketplace you can throw away. See "Load test" in the README.
import http from 'k6/http'
import exec from 'k6/execution'
import { check, fail, sleep } from 'k6'
import { Counter, Trend } from 'k6/metrics'

const api = required('API_URL')
const keycloak = required('KEYCLOAK_URL')
const adminPassword = required('KEYCLOAK_ADMIN_PASSWORD')
const buyers = Number(__ENV.BUYERS || 200)
const units = Number(__ENV.UNITS || 10)
const viewers = Number(__ENV.VIEWERS || 50)

const bought = new Counter('flash_sale_bought')
const refused = new Counter('flash_sale_refused')
const unexpected = new Counter('flash_sale_unexpected')
const placing = new Trend('flash_sale_placing', true)

// A Buyer who comes too late gets a 409: that's the point, not a failure.
http.setResponseCallback(http.expectedStatuses({ min: 200, max: 299 }, 409))

export const options = {
  setupTimeout: '3m',
  scenarios: {
    race: { executor: 'per-vu-iterations', exec: 'race', vus: buyers, iterations: 1, maxDuration: '1m' },
    crowd: { executor: 'constant-vus', exec: 'watch', vus: viewers, duration: '20s' },
  },
  thresholds: {
    flash_sale_bought: [`count==${units}`],
    flash_sale_refused: [`count==${buyers - units}`],
    flash_sale_unexpected: ['count==0'],
    flash_sale_placing: ['p(95)<3000'],
    'http_req_duration{name:product}': ['p(95)<1000'],
    http_req_failed: ['rate==0'],
  },
}

export function setup() {
  const run = Date.now().toString(36)
  const accounts = Array.from({ length: buyers + 1 }, (_, i) => ({ username: `load-${run}-${i}`, password: `${run}-${Math.random().toString(36).slice(2)}` }))
  const tokens = []
  // In small batches: hashing passwords is slow on purpose, and the admin token lasts a minute.
  for (let i = 0; i < accounts.length; i += 20) {
    const batch = accounts.slice(i, i + 20)
    const admin = token('master', 'admin-cli', 'admin', adminPassword)
    expect(http.batch(batch.map((a) => ['POST', `${keycloak}/admin/realms/micro-commerce/users`, JSON.stringify(keycloakAccount(a)), json(admin)])), 201)
    tokens.push(...expect(http.batch(batch.map((a) => ['POST', tokenUrl('micro-commerce'), passwordGrant('micro-commerce-tests', a.username, a.password)])), 200).map((r) => r.json('access_token')))
  }

  const [merchant, ...buyerTokens] = tokens
  post(merchant, '/api/me/merchant', { shopName: `Load ${run}`, pickupAddress: { street: '12 Le Loi', district: 'District 1', province: 'Ho Chi Minh City' } }, 201)
  const tree = http.get(`${api}/api/marketplace/categories`).json()
  const product = post(merchant, '/api/merchant/products', {
    name: `Load mug ${run}`,
    categoryId: firstLeaf(tree).id,
    options: [],
    variants: [{ optionValues: [], price: 100000, stock: 1000000, weightGrams: 400 }],
  }, 201)
  post(merchant, `/api/merchant/products/${product.id}/publish`, { version: product.version }, 200)
  const variantId = product.variants[0].id
  post(merchant, '/api/merchant/flash-sales', {
    startsAt: new Date().toISOString(),
    endsAt: new Date(Date.now() + 3600000).toISOString(),
    offers: [{ variantId, price: 60000, units }],
  }, 201)
  // Everyone has it in the Cart already and sees the Flash Sale price.
  const totals = expect(http.batch(buyerTokens.map((t) => ['POST', `${api}/api/cart/lines`, JSON.stringify({ variantId, quantity: 1 }), json(t)])), 200).map((r) => r.json('total'))
  return { productId: product.id, buyerTokens, total: totals[0], startAt: Date.now() + 3000 }
}

/** Every Buyer places a Checkout at the same moment. */
export function race({ buyerTokens, total, startAt }) {
  sleep(Math.max(0, startAt - Date.now()) / 1000)
  const response = http.post(`${api}/api/checkouts`, JSON.stringify({
    deliveryAddress: { recipientName: 'Bea Buyer', phone: '0901234567', street: '12 Lê Lợi', ward: 'Bến Thành', province: 'Hồ Chí Minh' },
    expectedTotal: total,
  }), json(buyerTokens[exec.scenario.iterationInTest], { name: 'checkout' }))

  placing.add(response.timings.duration)
  if (response.status === 201) bought.add(1)
  else if (response.status === 409) refused.add(1)
  else unexpected.add(1)
}

/** People who only look. */
export function watch({ productId }) {
  const response = http.get(`${api}/api/marketplace/products/${productId}`, { tags: { name: 'product' } })
  check(response, { 'never shows a negative quantity': (r) => r.status === 200 && r.json('variants.0.availability') >= 0 && (r.json('variants.0.flashSale.remaining') ?? 0) >= 0 })
  sleep(0.2)
}

/** After the race the Flash Sale is sold out and the normal price is back. */
export function teardown({ productId }) {
  const variant = http.get(`${api}/api/marketplace/products/${productId}`).json('variants.0')
  if (variant.flashSale !== null || variant.price !== 100000) fail(`The Flash Sale should be sold out: ${JSON.stringify(variant)}`)
}

function required(name) {
  return __ENV[name] || fail(`Set ${name}: see "Load test" in the README.`)
}

function json(bearer, tags = {}) {
  return { headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${bearer}` }, tags }
}

function expect(responses, status) {
  for (const r of responses) if (r.status !== status) fail(`${r.request.method} ${r.url} answered ${r.status}: ${r.body}`)
  return responses
}

function post(bearer, path, body, status) {
  return expect([http.post(api + path, JSON.stringify(body), json(bearer))], status)[0].json()
}

function tokenUrl(realm) {
  return `${keycloak}/realms/${realm}/protocol/openid-connect/token`
}

function passwordGrant(client, username, password) {
  return { grant_type: 'password', client_id: client, scope: 'openid', username, password }
}

function token(realm, client, username, password) {
  return expect([http.post(tokenUrl(realm), passwordGrant(client, username, password))], 200)[0].json('access_token')
}

function keycloakAccount({ username, password }) {
  return {
    username,
    email: `${username}@micro-commerce.test`,
    emailVerified: true,
    enabled: true,
    firstName: 'Load',
    lastName: 'Buyer',
    requiredActions: [],
    credentials: [{ type: 'password', value: password, temporary: false }],
  }
}

function firstLeaf(categories) {
  const [first] = categories
  return first.children.length === 0 ? first : firstLeaf(first.children)
}
