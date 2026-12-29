import { test, expect, type Page } from '@playwright/test';

// How cards slide, which only a real browser shows. Every board here is served by the test, and every slide is recorded.
type Card = { id: string; stage: string; [k: string]: unknown };
const j = (id: string, stage: string, extra = {}): Card => ({
  id, stage, round: 1, title: `Search todos ${id}`, target: 'sim/sandbox', createdAt: '2026-12-01T12:00:00Z',
  approvedAt: '2026-12-01T12:00:00Z', updatedAt: '2026-12-01T12:00:00Z', history: [], ...extra,
});

async function serve(page: Page, state: { jobs: Card[]; merging: string[] }) {
  await page.addInitScript(() => {
    const slides: string[] = [];
    (window as unknown as { slides: string[] }).slides = slides;
    const animate = Element.prototype.animate;
    Element.prototype.animate = function (...args) {
      const card = (this as HTMLElement).dataset?.card;
      if (card) slides.push(card);
      return animate.apply(this, args);
    };
  });
  await page.route('**/api/ideate/config', (r) => r.fulfill({ json: { enabled: true } }));
  await page.route('**/state/board.json', (r) => r.fulfill({ body: JSON.stringify({ jobs: state.jobs, ideas: [] }) }));
  await page.route('**/state/events.jsonl', (r) => r.fulfill({ body: '' }));
  await page.route('**/api/sessions', (r) => r.fulfill({ json: [] }));
  await page.route('**/api/merging', (r) => r.fulfill({ json: state.merging }));
}
const slides = (page: Page) => page.evaluate(() => (window as unknown as { slides: string[] }).slides);

test('scrolling the page slides no card', { tag: '@smoke' }, async ({ page }) => {
  await serve(page, { jobs: Array.from({ length: 12 }, (_, i) => j(`J-${i + 1}`, 'done')), merging: [] });
  await page.setViewportSize({ width: 1280, height: 500 });
  await page.goto('/');
  await expect(page.locator('[data-card="J-12"]')).toBeVisible();
  await page.waitForTimeout(500);
  const before = (await slides(page)).length;
  await page.mouse.wheel(0, 300);
  await expect.poll(() => page.evaluate(() => scrollY)).toBeGreaterThan(100);
  await page.waitForTimeout(3500);   // two polls, each of which draws the board again
  expect((await slides(page)).slice(before)).toEqual([]);
});

test('a dropped card goes to Done at once and slides once, however often the board is drawn while it merges', { tag: '@smoke' }, async ({ page }) => {
  const state = { jobs: [j('J-1', 'done'), j('J-2', 'ready'), j('J-3', 'ready')], merging: [] as string[] };
  await serve(page, state);
  let finish = () => {};
  const held = new Promise<void>((r) => { finish = r; });
  await page.route('**/api/jobs/J-2/move', async (r) => {
    state.merging = ['J-2'];
    await held;
    state.jobs = [j('J-1', 'done'), j('J-2', 'done'), j('J-3', 'ready')];
    state.merging = [];
    await r.fulfill({ json: { ok: true, message: 'ok' } });
  });
  await page.goto('/');
  const done = page.locator('[data-column="done"]');
  await page.locator('[data-card="J-2"] .title').dragTo(done);
  await expect(done.locator('[data-card="J-2"] [data-merging]')).toBeVisible({ timeout: 500 });
  await page.waitForTimeout(2500);
  finish();
  await expect(done.locator('[data-card="J-2"] [data-merging]')).toHaveCount(0);
  await page.waitForTimeout(1000);
  await expect(done.locator('[data-card="J-2"]')).toBeVisible();
  expect((await slides(page)).filter((c) => c === 'J-2')).toEqual(['J-2']);
});

test('a card dropped on Building stays there while its note is written, and slides back when that is given up', { tag: '@smoke' }, async ({ page }) => {
  await serve(page, { jobs: [j('J-1', 'build'), j('J-2', 'ready'), j('J-3', 'ready')], merging: [] });
  await page.goto('/');
  const building = page.locator('[data-column="building"]');
  await page.locator('[data-card="J-2"] .title').dragTo(building);
  await expect(page.locator('#rework-note')).toBeFocused();
  await expect(building.locator('[data-card="J-2"] [data-needs-note]')).toBeVisible();
  await page.waitForTimeout(2000);   // a poll, which must not start it again
  expect((await slides(page)).filter((c) => c === 'J-2')).toEqual(['J-2']);
  await page.keyboard.press('Escape');
  await expect(page.locator('[data-column="ready"] [data-card="J-2"] [data-merge]')).toBeVisible();
  expect((await slides(page)).filter((c) => c === 'J-2')).toEqual(['J-2', 'J-2']);
});
