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
    j('J-1', 'deploy', { deploy: { status: 'canary', attempts: 0 } }), j('J-2', 'approved'), j('J-3', 'ready', { reviews: pass, deploy: up }), j('J-4', 'build'),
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
    await expect(page.locator('[data-column]')).toHaveCount(5);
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

  test('Prototype comes in its usual place, and goes, without a reload; a canary brings no column', async ({ page }) => {
    const state = { jobs: [j('J-2', 'approved')], sessions: [] as object[], canary: { status: 'pass' } as object };
    await serve(page, state);
    await page.goto('/');
    const names = () => page.locator('[data-column]').evaluateAll((cs) => cs.map((c) => (c as HTMLElement).dataset.column));
    await expect(column(page, 'building').locator('[data-card="J-2"] [data-approved]')).toHaveText('Approved');
    expect(await names()).toEqual(['ideas', 'building', 'ready', 'done']);
    state.canary = { status: 'running', startedAt: at(1), phase: 'deploy' };
    state.sessions = busy().sessions;
    await expect.poll(names).toEqual(['ideas', 'prototype', 'building', 'ready', 'done']);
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
      await expect(infos).toHaveCount(5);
      for (let i = 0; i < 5; i++) {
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
      for (let i = 0; i < 5; i++) {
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

// Spec 40, U4: the job window is laid out as the session window is.
test.describe('the job window', () => {
  const spec = `# Spec: Search\n\n${Array.from({ length: 60 }, (_, i) => `- [ ] AC${i}: what matched is highlighted in each result`).join('\n')}`;
  async function open(page: Page) {
    await serve(page, { jobs: [j('J-3', 'ready', { reviews: pass, deploy: up, pr: { number: 3, url: 'https://github.com/sim/sandbox/pull/3' }, gate: { build: '0', test: '0' } })] });
    await page.route('**/state/jobs/J-3/spec.md', (r) => r.fulfill({ body: spec }));
    await page.goto('/');
    await page.locator('[data-card="J-3"] .title').click();
    await page.locator('[data-tab="spec"]').click();
    await expect(page.locator('[data-act]')).toContainText('AC59');
  }
  for (const [width, height] of [[1280, 720], [1500, 900], [1920, 1080]]) {
    test(`shows the spec beside its facts, with every button in sight, at ${width} px`, { tag: '@smoke' }, async ({ page }) => {
      await page.setViewportSize({ width, height });
      await open(page);
      for (const id of ['#preview-btn', '#pr-btn', '#merge-btn', '#discard-btn', '#rework-note', '#rework-btn', '#modal [data-gate]', '#modal [data-cost]'])
        await expect(page.locator(id), id).toBeInViewport({ ratio: 1 });
      const main = (await page.locator('[data-act]').boundingBox())!, side = (await page.locator('#modal aside').boundingBox())!;
      expect(side.x).toBeGreaterThanOrEqual(main.x + main.width - 1);
      expect(main.height).toBeGreaterThan(height * 0.6);
      expect(await page.locator('#modal').evaluate((m) => [m, ...m.querySelectorAll('*')].some((e) => /auto|scroll/.test(getComputedStyle(e).overflowX) && e.scrollWidth > e.clientWidth + 1))).toBe(false);
    });
  }

  test('is one page on a phone, its buttons before the spec', async ({ page }) => {
    await page.setViewportSize({ width: 390, height: 844 });
    await open(page);
    await expect(page.locator('#merge-btn')).toBeInViewport({ ratio: 1 });
    expect((await page.locator('#modal aside').boundingBox())!.y).toBeLessThan((await page.locator('[data-act]').boundingBox())!.y);
    await page.locator('[data-act] li').last().scrollIntoViewIfNeeded();
    await expect(page.locator('[data-act] li').last()).toBeInViewport();
  });
});

test.describe('the session window', () => {
  const text = 'A todo app that is organized into projects';
  const long = 'Which of these should the Gantt chart show when a task was blocked and then went back to In progress? ';
  async function open(page: Page) {
    const summary = { id: 'S-9', text, status: 'idle', kind: 'repo', newTarget: true, target: 'sim/taskgantt', phase: { name: 'grill' } };
    const chat = Array.from({ length: 30 }, (_, i) => [
      { role: 'assistant', content: [{ type: 'text', text: `Round ${i}` }, { type: 'tool_use', id: `q${i}`, name: 'ask_questions', input: { questions: [1, 2, 3].map(() => ({ question: long })) } }] },
      { role: 'user', content: [{ type: 'tool_result', tool_use_id: `q${i}`, content: `${long}\n→ Yes` }] },
    ]).flat();
    const markdown = `# Product: taskgantt\n\n${Array.from({ length: 60 }, (_, i) => `## Feature ${i}\n\nA task can belong to several projects at once.`).join('\n\n')}`;
    await serve(page, { jobs: [], sessions: [summary] });
    await page.route('**/api/sessions/S-9', (r) => r.fulfill({ json: summary }));
    await page.route('**/state/sessions/S-9/session.json', (r) => r.fulfill({ json: { ...summary, model: 'opus', pending: { id: 'p', name: 'submit_product', input: { markdown } } } }));
    await page.route('**/state/sessions/S-9/chat.json', (r) => r.fulfill({ json: { messages: [{ role: 'user', content: 'prompt' }, ...chat] } }));
    await page.route('**/state/sessions/S-9/stream.jsonl', (r) => r.fulfill({ body: '' }));
    await page.goto('/');
    await page.locator('[data-session="S-9"]').click();
    await expect(page.locator('[data-brief]')).toBeVisible();
    await expect(page.locator('[data-log]')).toContainText('Round 29');
  }
  /** What scrolls in the window, and whether any of it scrolls sideways. */
  const scrollers = (page: Page) => page.locator('#modal').evaluate((m) => [m, ...m.querySelectorAll('*')].filter((e) => {
    const s = getComputedStyle(e);
    return /auto|scroll/.test(s.overflowY + s.overflowX) && (e.scrollHeight > e.clientHeight + 1 || e.scrollWidth > e.clientWidth + 1) && e.tagName !== 'TEXTAREA';
  }).map((e) => ({ x: e.getBoundingClientRect().x, sideways: e.scrollWidth > e.clientWidth + 1 })));

  for (const [width, height] of [[1280, 720], [1500, 900], [1920, 1080]]) {
    test(`shows the document beside the conversation, with every button in sight, at ${width} px`, { tag: '@smoke' }, async ({ page }) => {
      await page.setViewportSize({ width, height });
      await open(page);
      for (const id of ['#s-confirm-brief', '#s-send', '#s-msg']) await expect(page.locator(id)).toBeInViewport({ ratio: 1 });
      const doc = (await page.locator('[data-doc]').boundingBox())!, log = (await page.locator('[data-log]').boundingBox())!;
      expect(log.x).toBeGreaterThanOrEqual(doc.x + doc.width - 1);   // side by side, not one above the other
      expect(doc.height).toBeGreaterThan(height * 0.45);
      const s = await scrollers(page);
      expect(s).toHaveLength(2);
      expect(s.some((e) => e.sideways)).toBe(false);
    });
  }

  test('is one page with one scroll on a phone, its button still in sight', async ({ page }) => {
    await page.setViewportSize({ width: 390, height: 844 });
    await open(page);
    await expect(page.locator('#s-confirm-brief')).toBeInViewport({ ratio: 1 });
    const s = await scrollers(page);
    expect(s).toHaveLength(1);
    expect(s[0].sideways).toBe(false);
    await page.locator('#s-msg').scrollIntoViewIfNeeded();
    await expect(page.locator('#s-msg')).toBeInViewport({ ratio: 1 });
  });
});
