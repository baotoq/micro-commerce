const KEY = 'visitor'

/**
 * A random name for this browser, so that a feature flag that is on for some visitors stays the same for each of them. It says
 * nothing about who they are, and goes along with searches only.
 */
export function visitorId(): string {
  try {
    const known = localStorage.getItem(KEY)
    if (known) return known
    const id = crypto.randomUUID()
    localStorage.setItem(KEY, id)
    return id
  } catch {
    // The browser keeps nothing for this site.
    return 'nobody'
  }
}
