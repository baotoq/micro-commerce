import { sendJson } from '../api'

/** Router state a Product link carries when it is opened from search results. */
export type FromSearch = { searchQuery?: string } | null

// Recording is best effort: a visitor never sees it fail (030 FR-009).
const ignore = () => {}

/** Counts one submitted search. */
export function recordSearch(query: string): void {
  sendJson('/api/marketplace/searches', { body: { query } }).catch(ignore)
}

/** Counts one opening of a Product's page. The token lets the API leave out the Product's own Merchant. */
export function recordProductView(productId: string, searchQuery: string | undefined, token: string | undefined): void {
  sendJson(`/api/marketplace/products/${productId}/views`, { token, body: searchQuery ? { searchQuery } : {} }).catch(ignore)
}

/** How views compare with the period before; "New" when there were none, so nothing is divided by zero. */
export function describeChange(current: number, previous: number): string {
  if (previous === 0) return current === 0 ? 'No change' : 'New'
  const percent = Math.round(((current - previous) / previous) * 100)
  return percent === 0 ? 'No change' : `${percent > 0 ? '+' : '−'}${Math.abs(percent)}%`
}

/** A round axis maximum at or above `value`, always even so the middle gridline is a whole number. */
export function axisMax(value: number): number {
  if (value <= 4) return 4
  const step = 10 ** Math.floor(Math.log10(value))
  return [1, 1.2, 1.6, 2, 3, 4, 6, 8, 10].map((m) => Math.round(m * step)).find((m) => m >= value && m % 2 === 0) ?? 10 * step
}
