// The service worker (045). It keeps one file, the page that says the shop can't be reached, and nothing else: prices,
// stock, Carts and Orders always come from the network, and nothing of an Account stays on the phone.

// Raise the number when offline.html changes, so that browsers fetch it again.
const CACHE = 'offline-1'
const OFFLINE_PAGE = '/offline.html'

self.addEventListener('install', (event) => {
  event.waitUntil(
    caches
      .open(CACHE)
      .then((cache) => cache.add(new Request(OFFLINE_PAGE, { cache: 'reload' })))
      .then(() => self.skipWaiting()),
  )
})

self.addEventListener('activate', (event) => {
  event.waitUntil(
    (async () => {
      const old = (await caches.keys()).filter((name) => name !== CACHE)
      await Promise.all(old.map((name) => caches.delete(name)))
      // The browser asks for the page while this worker starts, so it makes no page slower.
      await self.registration.navigationPreload?.enable()
      await self.clients.claim()
    })(),
  )
})

self.addEventListener('fetch', (event) => {
  // Only opening a page. The browser handles everything else as if there were no service worker.
  if (event.request.mode === 'navigate') event.respondWith(openPage(event))
})

async function openPage(event) {
  try {
    return (await event.preloadResponse) ?? (await fetch(event.request))
  } catch {
    return (await caches.match(OFFLINE_PAGE)) ?? Response.error()
  }
}
