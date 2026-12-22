import { test, expect } from '@playwright/test';
import { spawn } from 'node:child_process';
import { createServer, type RequestListener, type Server } from 'node:http';
import { mkdtempSync } from 'node:fs';
import type { AddressInfo } from 'node:net';
import os from 'node:os';
import path from 'node:path';

// Deploy step 7a, the sign-in itself: signin-smoke.mjs against a local front end and a local identity provider.
const script = path.resolve(import.meta.dirname, '../../scripts/signin-smoke.mjs');
const listen = (on: RequestListener) => new Promise<Server>((resolve) => { const s = createServer(on); s.listen(0, '127.0.0.1', () => resolve(s)); });
const at = (s: Server) => `http://127.0.0.1:${(s.address() as AddressInfo).port}`;

/** The app's page: `main` before the header, so a test proves which Sign in was clicked. /api/me answers `me`. */
async function app(main: string, me = 200) {
  let provider = '';
  const front = await listen((req, res) => {
    const u = new URL(req.url!, 'http://x');
    if (u.pathname === '/api/me') { res.writeHead(me); res.end('{}'); return; }
    res.writeHead(200, { 'content-type': 'text/html' });
    res.end(u.searchParams.has('back')
      ? `<body><header><button>Sign out</button></header><script>
          console.error('sign-in of qa@x.test with pw-1 failed at ' + location.origin + '/cb?code=c0de, eyJhbGciOi.eyJzdWIi.c2ln');
          fetch('/api/me?access_token=t0ken')</script></body>`
      : `<body>${main}<header><button onclick="location.href='${provider}'">Sign in</button></header></body>`);
  });
  const idp = await listen((_, res) => {
    res.writeHead(200, { 'content-type': 'text/html' });
    res.end(`<form onsubmit="event.preventDefault(); location.href='${at(front)}/?back=1'"><input type="email"><input type="password"><button type="submit">Next</button></form>`);
  });
  provider = at(idp);
  return { front, close: () => { front.close(); idp.close(); } };
}

function signIn(front: Server, seconds: number): Promise<{ code: number | null; out: string }> {
  const child = spawn('node', [script, '--url', at(front), '--user', 'qa@x.test', '--shots', mkdtempSync(path.join(os.tmpdir(), 'signin-')), '--seconds', String(seconds)]);
  child.stdin.end('pw-1');
  let out = '';
  child.stdout.on('data', (d) => { out += d; });
  return new Promise((resolve) => child.on('close', (code) => resolve({ code, out })));
}

test.describe('the sign-in smoke', () => {
  test("clicks the header's Sign in when the page has one of its own", async () => {
    const a = await app('<main><button onclick="document.title=1">Sign in</button></main>');
    try {
      const r = await signIn(a.front, 12);
      expect(r.out).toContain('step: /api/me answered 200');
      expect(r.code).toBe(0);
    } finally { a.close(); }
  });

  test('a failure names the console errors and the failing responses, with no token, query or password', async () => {
    const a = await app('', 500);
    try {
      const r = await signIn(a.front, 6);
      expect(r.code).toBe(1);
      expect(r.out).toContain(`failed: GET ${at(a.front)}/api/me 500`);
      expect(r.out).toMatch(/console: sign-in of qa@x\.test with \*\*\* failed at http:\S+\/cb/);
      for (const secret of ['t0ken', 'c0de', 'eyJ', 'pw-1']) expect(r.out).not.toContain(secret);
    } finally { a.close(); }
  });
});
