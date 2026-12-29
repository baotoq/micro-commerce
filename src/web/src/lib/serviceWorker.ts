/** Only for the page that says the shop can't be reached (public/sw.js). The shop works without it, so nothing waits for it. */
export function startServiceWorker() {
  if (!('serviceWorker' in navigator)) return
  navigator.serviceWorker.register('/sw.js').catch((error: unknown) => console.warn('The service worker could not start', error))
}
