import { test, expect } from '@playwright/test';
import { spawn } from 'node:child_process';
import { createServer, type RequestListener, type Server } from 'node:http';
import { existsSync, mkdtempSync, readFileSync, writeFileSync } from 'node:fs';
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
    if (u.pathname === '/api/slow') { setTimeout(() => { res.writeHead(200); res.end('{}'); }, 2500); return; }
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

function signIn(front: Server, seconds: number, shots = mkdtempSync(path.join(os.tmpdir(), 'signin-')), ...extra: string[]): Promise<{ code: number | null; out: string }> {
  const child = spawn('node', [script, '--url', at(front), '--user', 'qa@x.test', '--shots', shots, '--seconds', String(seconds), ...extra]);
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

// Spec 38: `factory screens`, the live preview and the approved prototype side by side.
test.describe('the screens', () => {
  /** A PNG's width and height, from its header. */
  const size = (f: string) => { const b = readFileSync(f); return [b.readUInt32BE(16), b.readUInt32BE(20)]; };

  test('are taken of the preview, signed in, and of the prototype, after each side\'s own steps', async () => {
    const a = await app('');
    const dir = mkdtempSync(path.join(os.tmpdir(), 'screens-'));
    writeFileSync(path.join(dir, 'index.html'), `<body style="margin:0;height:100px"><button onclick="b.hidden=false">Add todo</button>
      <label>Title <input oninput="document.body.style.height = this.value"></label><p id="b" hidden>open</p><img src="http://127.0.0.1:1/x.png"></body>`);
    const list = path.join(dir, 'screens.json');
    writeFileSync(list, JSON.stringify([
      { name: 'home', preview: { path: '/' }, prototype: { path: 'index.html', do: [{ click: 'Add todo' }, { fill: 'Title', with: '2000px' }, { press: 'Tab' }] }, width: 390 },
      { name: 'gone', preview: { path: '/', do: [{ click: 'Tags' }] }, prototype: { path: 'index.html' } },
    ]));
    try {
      const r = await signIn(a.front, 30, dir, '--screens', list, '--prototype', dir);
      expect(r.code, r.out).toBe(0);
      for (const n of ['home', 'gone']) for (const side of ['preview', 'prototype']) {
        expect(existsSync(path.join(dir, `${n}-${side}.png`))).toBe(true);
        expect(r.out).toContain(`screen: ${path.join(dir, `${n}-${side}.png`)}`);
      }
      expect(size(path.join(dir, 'home-prototype.png'))).toEqual([390, 2000]);
      expect(size(path.join(dir, 'home-preview.png'))[0]).toBe(390);
      expect(size(path.join(dir, 'gone-preview.png'))[0]).toBe(1280);
      expect(r.out).toContain("problem: gone preview: step 1: nothing to click named 'Tags'");
      expect(r.out.match(/problem:/g)).toHaveLength(1);
    } finally { a.close(); }
  });

  // Spec 43: a `- Design: new` job has no prototype to compare with.
  test('are taken of the app alone without a prototype', async () => {
    const a = await app('');
    const dir = mkdtempSync(path.join(os.tmpdir(), 'screens-'));
    const list = path.join(dir, 'screens.json');
    writeFileSync(list, JSON.stringify([{ name: 'home', preview: { path: '/' } }]));
    try {
      const r = await signIn(a.front, 30, dir, '--screens', list);
      expect(r.code, r.out).toBe(0);
      expect(r.out.match(/screen: .*/g)).toEqual([`screen: ${path.join(dir, 'home-preview.png')}`]);
    } finally { a.close(); }
  });

  // Spec 43: a picture taken while a save still ran showed a spinner and none of what was added.
  test('are taken once what the last step asked the server for has come back', async () => {
    const a = await app(`<body style="margin:0"><button onclick="fetch('/api/slow').then(() => { document.body.style.height = '3000px' })">Save</button>`);
    const dir = mkdtempSync(path.join(os.tmpdir(), 'screens-'));
    const list = path.join(dir, 'screens.json');
    writeFileSync(list, JSON.stringify([{ name: 'saved', preview: { path: '/', do: [{ click: 'Save' }] } }]));
    try {
      const r = await signIn(a.front, 30, dir, '--screens', list);
      expect(r.code, r.out).toBe(0);
      expect(size(path.join(dir, 'saved-preview.png'))[1]).toBeGreaterThanOrEqual(3000);
    } finally { a.close(); }
  });

  // J-063: FluentUI keeps its <input> in a shadow root behind <label for>; a list had the field's name; and the page's
  // own button, under the open dialog, had the name of the dialog's.
  test('fill a component\'s inner input by its label, and click the one of two buttons that can be clicked', async () => {
    const a = await app('');
    const dir = mkdtempSync(path.join(os.tmpdir(), 'screens-'));
    writeFileSync(path.join(dir, 'index.html'), `<body style="margin:0;height:100px"><button id="page">Add todo</button><ul aria-label="Title"><li>chip</li></ul>
      <div style="position:fixed;inset:0;background:#fff"><label for="f">Title <span aria-hidden="true">*</span></label><x-field id="f"></x-field>
      <button onclick="document.body.style.height = f.shadowRoot.querySelector('input').value">Add todo</button></div>
      <button style="position:absolute;top:0" hidden>Add todo</button>
      <script>customElements.define('x-field', class extends HTMLElement { connectedCallback() { this.attachShadow({ mode: 'open' }).innerHTML = '<input>' } })</script></body>`);
    const list = path.join(dir, 'screens.json');
    writeFileSync(list, JSON.stringify([
      { name: 'form', preview: { path: '/' }, prototype: { path: 'index.html', do: [{ fill: 'Title', with: '1700px' }, { click: 'Add todo' }] } }]));
    try {
      const r = await signIn(a.front, 30, dir, '--screens', list, '--prototype', dir);
      expect(r.out).not.toContain('problem:');
      expect(size(path.join(dir, 'form-prototype.png'))).toEqual([1280, 1700]);
    } finally { a.close(); }
  });
});
