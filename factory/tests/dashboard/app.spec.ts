import { test, expect } from '@playwright/test';

// Spec 25: the board is an installable app. The page links a valid manifest whose icons are served, and the service
// worker (which caches nothing) registers and controls the page.
test.describe('the installable app', () => {
  test('the manifest is served and valid, and its icons are PNGs', { tag: '@smoke' }, async ({ page, request }) => {
    await page.goto('/');
    await expect(page.locator('link[rel="manifest"]')).toHaveAttribute('href', '/manifest.webmanifest');
    const res = await request.get('/manifest.webmanifest');
    expect(res.status()).toBe(200);
    expect(res.headers()['content-type']).toContain('application/manifest+json');
    const m = await res.json();
    expect([m.name, m.display, m.start_url]).toEqual(['AI Factory', 'standalone', '/']);
    for (const icon of m.icons) {
      const r = await request.get(icon.src);
      expect(r.status(), icon.src).toBe(200);
      expect(r.headers()['content-type']).toContain('image/png');
    }
  });

  test('the service worker registers on the local board', { tag: '@smoke' }, async ({ page }) => {
    await page.goto('/');
    const scope = await page.evaluate(async () => (await navigator.serviceWorker.ready).scope);
    expect(new URL(scope).pathname).toBe('/');
  });
});
