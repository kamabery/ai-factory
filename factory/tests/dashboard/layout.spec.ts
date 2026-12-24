import { test, expect, type Page } from '@playwright/test';

// The board's layout (specs 37, 39 and 40): what only a real browser can measure. Every board here is served by the test.
type Card = { id: string; stage: string; [k: string]: unknown };
const at = (m: number) => new Date(Date.UTC(2026, 11, 1, 12, m)).toISOString();
const j = (id: string, stage: string, extra = {}): Card => ({
  id, stage, round: 1, title: `Search todos by title and tag, and highlight what matched in ${id}`, target: 'sim/sandbox',
  createdAt: at(1), approvedAt: at(1), updatedAt: at(1), history: [], costUsd: 4.21, ...extra,
});
const pass = { security: 'PASS', code: 'PASS', ux: 'PASS', ui: 'PASS' };
const up = { status: 'up', urls: { frontend: 'http://localhost:4318/preview-of-j-3', api: null } };
const column = (page: Page, name: string) => page.locator(`[data-column="${name}"]`);

async function serve(page: Page, state: { jobs: Card[]; sessions?: object[]; canary?: object }) {
  await page.route('**/api/ideate/config', (r) => r.fulfill({ json: { enabled: true, deploys: true } }));
  await page.route('**/api/canary', (r) => r.fulfill({ json: { due: false, reasons: [], typicalMinutes: 12 } }));
  await page.route('**/state/board.json', (r) => r.fulfill({ body: JSON.stringify({ jobs: state.jobs, ideas: [] }) }));
  await page.route('**/state/events.jsonl', (r) => r.fulfill({ body: '' }));
  await page.route('**/state/canary.json', (r) => r.fulfill({ body: JSON.stringify(state.canary ?? {}) }));
  await page.route('**/api/sessions', (r) => r.fulfill({ json: state.sessions ?? [] }));
}

const busy = () => ({
  jobs: [
    j('J-1', 'canary'), j('J-2', 'approved'), j('J-3', 'ready', { reviews: pass, deploy: up }), j('J-4', 'build'),
    j('J-5', 'blocked', { flag: { reason: 'max-rounds', detail: 'Two reviewers disagree about the 5 MB file limit.' } }),
    ...['J-6', 'J-7', 'J-8', 'J-9'].map((id) => j(id, 'done', { reviews: pass })),
  ],
  sessions: [
    { id: 'S-1', text: 'a history page', status: 'idle', idea: 'I-1', target: 'sim/sandbox', phase: { name: 'prototype', files: 2 } },
    { id: 'S-2', text: 'share a list', status: 'idle', target: 'sim/sandbox', phase: { name: 'brief' } },
  ],
});

test.describe('the board layout', () => {
  test('with every column in use no card is narrower than 200 px, and at 1500 px the board does not scroll sideways', { tag: '@smoke' }, async ({ page }) => {
    await serve(page, busy());
    await page.goto('/');
    await expect(page.locator('[data-column]')).toHaveCount(6);
    for (const width of [1280, 1500, 1920]) {
      await page.setViewportSize({ width, height: 900 });
      const widths = await page.locator('#board .card').evaluateAll((cs) => cs.map((c) => c.getBoundingClientRect().width));
      expect(Math.min(...widths), `narrowest card at ${width} px`).toBeGreaterThanOrEqual(200);
      const over = await page.locator('#board').evaluate((b) => b.scrollWidth - b.clientWidth);
      if (width >= 1500) expect(over, `sideways scroll at ${width} px`).toBeLessThanOrEqual(0);
      // The page itself never scrolls sideways: only the board does.
      expect(await page.evaluate(() => document.documentElement.scrollWidth - innerWidth)).toBeLessThanOrEqual(0);
    }
  });

  test('Canary and Prototype come in their usual place, and go, without a reload', async ({ page }) => {
    const state = { jobs: [j('J-2', 'approved')], sessions: [] as object[], canary: { status: 'pass' } as object };
    await serve(page, state);
    await page.goto('/');
    const names = () => page.locator('[data-column]').evaluateAll((cs) => cs.map((c) => (c as HTMLElement).dataset.column));
    await expect(column(page, 'building').locator('[data-card="J-2"] [data-approved]')).toHaveText('Approved');
    expect(await names()).toEqual(['ideas', 'building', 'ready', 'done']);
    state.canary = { status: 'running', startedAt: at(1), phase: 'deploy' };
    await expect.poll(names).toEqual(['ideas', 'canary', 'building', 'ready', 'done']);
    state.sessions = busy().sessions;
    await expect.poll(names).toEqual(['ideas', 'prototype', 'canary', 'building', 'ready', 'done']);
    state.sessions = [];
    state.canary = { status: 'pass' };
    await expect.poll(names).toEqual(['ideas', 'building', 'ready', 'done']);
  });

  for (const colorScheme of ['light', 'dark'] as const) {
    test(`every column explains itself by hover, keyboard and tap (${colorScheme})`, async ({ browser }) => {
      const context = await browser.newContext({ colorScheme, hasTouch: true, viewport: { width: 1500, height: 900 } });
      const page = await context.newPage();
      await serve(page, { ...busy(), jobs: busy().jobs.filter((x) => x.stage !== 'done') });   // Done is a strip
      await page.goto('/');
      const tip = page.getByRole('tooltip');
      const infos = page.locator('[data-info]');
      await expect(infos).toHaveCount(6);
      for (let i = 0; i < 6; i++) {
        await infos.nth(i).hover();
        await expect(tip).toBeInViewport({ ratio: 1 });
      }
      await page.mouse.move(700, 890);
      await expect(tip).toHaveCount(0);
      await infos.nth(0).focus();
      await expect(tip).toContainText('Your move: answer its questions');
      await page.keyboard.press('Escape');
      await expect(tip).toHaveCount(0);

      await page.setViewportSize({ width: 390, height: 844 });
      for (let i = 0; i < 6; i++) {
        await infos.nth(i).scrollIntoViewIfNeeded();
        await infos.nth(i).tap();
        await expect(tip).toHaveCount(1);
        await expect(tip).toBeInViewport({ ratio: 1 });
      }
      expect(await page.evaluate(() => document.documentElement.scrollWidth - innerWidth)).toBeLessThanOrEqual(0);
      await context.close();
    });
  }

  test('a ready card opens its preview and merges from its buttons, and drops on the empty Building strip to go back', { tag: '@smoke' }, async ({ page, context }) => {
    await serve(page, { jobs: [j('J-3', 'ready', { reviews: pass, deploy: up })] });
    const moves: unknown[] = [];
    await page.route('**/api/jobs/J-3/move', (r) => { moves.push(r.request().postDataJSON()); return r.fulfill({ json: { ok: true, message: 'ok' } }); });
    await page.goto('/');
    const c = page.locator('[data-card="J-3"]');
    const [preview] = await Promise.all([context.waitForEvent('page'), c.getByRole('link', { name: 'Open preview' }).click()]);
    expect(preview.url()).toBe(up.urls.frontend);
    await preview.close();
    await c.getByRole('button', { name: 'Merge' }).click();
    await expect.poll(() => moves).toEqual([{ to: 'done' }]);
    await expect(page.locator('#backdrop')).not.toHaveClass(/open/);

    await expect(column(page, 'building')).toHaveAttribute('data-strip', '');
    await c.locator('.title').dragTo(column(page, 'building'));
    await expect(page.locator('#rework-note')).toBeVisible();
    expect(moves).toHaveLength(1);
  });
});
