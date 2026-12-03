import { test, expect } from '@playwright/test';
import { spawn } from 'node:child_process';
import { createServer, type Server } from 'node:http';
import { mkdtempSync } from 'node:fs';
import type { AddressInfo } from 'node:net';
import os from 'node:os';
import path from 'node:path';

// Deploy step 7b's read step (spec 26): signin-smoke.mjs --read, signed out, against a local front end.
const script = path.resolve(import.meta.dirname, '../../scripts/signin-smoke.mjs');

// /items fetches /api/auth/config (200, as the SPA does first) and then /api/items (answering `api`, after `delay` ms);
// /cold/items fetches only /api/items, as an SPA whose API is still scaling from zero; /server makes no /api/ call, as a
// server-rendered front end.
// /api/items/0 is the miss read (spec 27): it answers `miss` (404 by default) when it carries the list call's
// authorization header, else 401, as a signed-in API would.
function frontEnd(api: number, delay = 0, miss = 404): Promise<Server> {
  const server = createServer((req, res) => {
    if (req.url === '/api/auth/config') { res.writeHead(200, { 'content-type': 'application/json' }); res.end('{}'); return; }
    if (req.url === '/api/items/0') { res.writeHead(req.headers.authorization === 'Bearer t1' ? miss : 401); res.end(); return; }
    if (req.url === '/api/items') { setTimeout(() => { res.writeHead(api, { 'content-type': 'application/json' }); res.end('[]'); }, delay); return; }
    res.writeHead(200, { 'content-type': 'text/html' });
    res.end(req.url === '/items'
      ? '<html><body><ul id="list"></ul><script>fetch("/api/auth/config").then(() => fetch("/api/items", { headers: { authorization: "Bearer t1" } }))</script></body></html>'
      : req.url === '/cold/items'
        ? '<html><body><ul id="list"></ul><script>fetch("/api/items", { headers: { authorization: "Bearer t1" } })</script></body></html>'
        : '<html><body><h1>server rendered</h1></body></html>');
  });
  return new Promise((resolve) => server.listen(0, '127.0.0.1', () => resolve(server)));
}

// Async: a spawnSync would block this process, and with it the front end above.
function read(server: Server, page: string, seconds: number): Promise<{ code: number | null; out: string }> {
  const url = `http://127.0.0.1:${(server.address() as AddressInfo).port}`;
  const shots = mkdtempSync(path.join(os.tmpdir(), 'readstep-'));
  const child = spawn('node', [script, '--url', url, '--shots', shots, '--seconds', String(seconds), '--read', page], { stdio: ['ignore', 'pipe', 'pipe'] });
  let out = '';
  child.stdout.on('data', (d) => { out += d; });
  return new Promise((resolve) => child.on('close', (code) => resolve({ code, out })));
}

test.describe('the read step', () => {
  test('passes when the trace page loads and its /api/ call answers 200, with no sign-in', async () => {
    const server = await frontEnd(200);
    try {
      const r = await read(server, '/items', 20);
      expect(r.out).toContain('step: read /items 200: GET /api/items 200');
      expect(r.code).toBe(0);
    } finally { server.close(); }
  });

  // J-046: the API was scaled to zero, its call took longer than 15 s, and the read passed as server-rendered.
  test('waits for a slow /api/ call rather than taking the page for server-rendered', async () => {
    test.setTimeout(60_000);
    const server = await frontEnd(200, 17_000);
    try {
      const r = await read(server, '/cold/items', 40);
      expect(r.out).toContain('step: read /cold/items 200: GET /api/items 200');
      expect(r.code).toBe(0);
    } finally { server.close(); }
  });

  // Spec 27: the list logs at Debug, so a not-found by id, logged at Information, is what proves logs in Azure.
  test('replays the resource call with /0 and its headers, and prints the miss read', async () => {
    const server = await frontEnd(200);
    try {
      const r = await read(server, '/items', 20);
      expect(r.out).toContain('step: miss /api/items/0 404');
      expect(r.code).toBe(0);
    } finally { server.close(); }
  });

  test('fails when the miss read does not answer 404', async () => {
    const server = await frontEnd(200, 0, 200);
    try {
      const r = await read(server, '/items', 20);
      expect(r.out).toContain('error: miss read GET /api/items/0 answered 200, not 404');
      expect(r.code).toBe(1);
    } finally { server.close(); }
  });

  test('passes a server-rendered page that makes no /api/ call from the browser', async () => {
    const server = await frontEnd(200);
    try {
      const r = await read(server, '/server', 3);
      expect(r.out).toContain('step: read /server 200: no /api/ call from the browser');
      expect(r.code).toBe(0);
    } finally { server.close(); }
  });

  test('fails with the calls it saw when the resource never answers 200, whatever else did', async () => {
    const server = await frontEnd(500);
    try {
      const r = await read(server, '/items', 3);
      expect(r.out).toContain('error: read /items answered 200, then GET /api/auth/config 200, GET /api/items 500');
      expect(r.code).toBe(1);
    } finally { server.close(); }
  });
});
