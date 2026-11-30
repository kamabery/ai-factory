// The AI factory's service worker (spec 25): it only makes the board installable as an app. It caches nothing, so every
// request (the page, /api, /state) goes to the server as if there were no worker.
self.addEventListener('install', () => self.skipWaiting())
self.addEventListener('activate', (event) => event.waitUntil(self.clients.claim()))

// A click on a notification brings the board's window forward.
self.addEventListener('notificationclick', (event) => {
  event.notification.close()
  event.waitUntil(
    self.clients.matchAll({ type: 'window' }).then((windows) => (windows.length > 0 ? windows[0].focus() : self.clients.openWindow('/'))),
  )
})
