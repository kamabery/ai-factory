// Deploy step 7a, the sign-in smoke (see "Deploy" in docs/FACTORY-CONTRACT.md).
//
//   node signin-smoke.mjs --url <front end> --user <qa user> --shots <dir> [--seconds 120] [--read <path>]
//   node signin-smoke.mjs --url <front end> --shots <dir> --read <path>      (no sign-in)
//   (the password on stdin, never as an argument)
//
// --read <path> is deploy step 7b's read step (spec 26): once signed in, or at once without --user, it loads
// <url><path> and passes when the page answered 200 and the browser's /api/ call for the page's resource (a path
// containing --resource <name> (spec 42), else the last segment of <path>, without case) answered 200; other calls, /api/auth/config say, do not count
// (canary 42). A server-rendered front end, whose browser asked for no /api/ call in 15 s, passes on the page's 200. A
// call asked for but not yet answered is waited for until --seconds, not taken for none: an API scaling from zero can
// take longer than 15 s (J-046). It prints `step: read <path> <status>`, then makes the miss read (spec 27): the
// resource call again with /0 and its authorization header, which must answer 404 (`step: miss <path>/0 404`). A 500 from a preview still scaling from zero
// is reloaded every 15 s until --seconds.
//
// --writes <file> --trace <32 hex> (spec 29) come with --read: after the read, it sends the file's writes (a JSON array of
// { path, method = POST, body? }, already checked by the CLI) in order, with the read's authorization header and that
// trace id. {name} in a path is that property of the latest answer that had it. It prints `step: write <method> <path>
// <status>` for each, and fails on the first that does not answer 2xx.
//
// --screens <file> [--prototype <dir>] (spec 38), once signed in or at once without --user: each screen of the file (already
// checked by the CLI; contract, "The SRE stage") is taken in the preview and in the prototype, to
// <shots>/<name>-preview.png and <name>-prototype.png. It prints `screen: <path>`, and `problem: <name> <side>: <why>`
// for a page or a step that did not work; the picture is taken all the same, since a missing thing is what it shows.
//
// Opens the front end headless, clicks Sign in, completes the identity provider's form as the QA
// user (Entra External ID: email, then password; Keycloak: both on one page), and passes when the
// browser is back on the front end's origin, the header shows Sign out, and the app's own
// GET /api/me (sent with the access token) answered 200. Prints one line per step reached
// (`step: ...`), then `url:` (no query), `error:`, the browser's `console:` errors, each `failed:` request (failed, or
// answered 400 or more; no query) and `screenshot:` on a failure, and exits 1.
// Never prints the password. Playwright comes from factory/tests/dashboard's node_modules.
import { createRequire } from 'node:module'
import { mkdirSync, readFileSync } from 'node:fs'
import { randomBytes } from 'node:crypto'
import { join, dirname, resolve } from 'node:path'
import { fileURLToPath, pathToFileURL } from 'node:url'

const here = dirname(fileURLToPath(import.meta.url))
const { chromium } = createRequire(join(here, '../tests/dashboard/package.json'))('playwright')

const arg = (name, fallback) => {
  const i = process.argv.indexOf(`--${name}`)
  return i > 0 && process.argv[i + 1] !== undefined ? process.argv[i + 1] : fallback
}
const url = arg('url')
const user = arg('user')
const shots = arg('shots', '.')
const seconds = Number(arg('seconds', '120'))
const read = arg('read')
const resource = read && (arg('resource') ?? read.split(/[?#]/)[0].split('/').filter(Boolean).pop() ?? '').toLowerCase()
const writes = arg('writes')
const trace = arg('trace')
const screens = arg('screens')
const prototype = arg('prototype')
if (!url || (!user && !read && !screens)) { console.log('error: usage: signin-smoke.mjs --url <front end> [--user <qa user>] --shots <dir> [--read <path>] [--screens <file> [--prototype <dir>]] (password on stdin)'); process.exit(2) }
if (read && !resource) { console.log(`error: read ${read} names no API resource: pass --resource`); process.exit(2) }

let password = ''
if (user) {
  for await (const chunk of process.stdin) password += chunk
  password = password.trim()
  if (!password) { console.log('error: no password on stdin'); process.exit(2) }
}

const step = (s) => console.log(`step: ${s}`)
const noQuery = (u) => { try { const x = new URL(u); return `${x.origin}${x.pathname}` } catch { return u } }
const origin = new URL(url).origin
let deadline = Date.now() + seconds * 1000
const left = () => Math.max(1, deadline - Date.now())
const sleep = (ms) => new Promise((r) => setTimeout(r, ms))

const browser = await chromium.launch()
const page = await browser.newPage()
const me = []
page.on('response', (r) => { if (new URL(r.url()).pathname.replace(/\/$/, '') === '/api/me') me.push(r.status()) })

// What the browser saw go wrong (spec 38), the newest 20 of each: J-062's failed sign-in left only the page's text, so
// nobody could name the cause. No line holds a token, a query or the password.
const clean = (s) => {
  const t = s.replace(/\s+/g, ' ').replace(/(https?:\/\/[^\s?#"']*)[?#][^\s"',)]*/g, '$1').replace(/eyJ[\w-]+(\.[\w-]*)*/g, '***')
    .replace(/((?:token|code|secret|password|assertion)["']?\s*[=:]\s*["']?)[^\s"',&)]+/gi, '$1***')
  return (password ? t.replaceAll(password, '***') : t).slice(0, 300)
}
const consoleErrors = []
const failures = []
page.on('console', (m) => { if (m.type() === 'error') consoleErrors.push(clean(m.text())) })
page.on('pageerror', (e) => consoleErrors.push(clean(String(e?.message ?? e))))
page.on('response', (r) => { if (r.status() >= 400) failures.push(`${r.request().method()} ${noQuery(r.url())} ${r.status()}`) })
page.on('requestfailed', (q) => failures.push(`${q.method()} ${noQuery(q.url())} ${q.failure()?.errorText ?? 'failed'}`))

async function fail(why) {
  let text = ''
  try { text = (await page.locator('body').innerText({ timeout: 2000 })).replace(/\s+/g, ' ').slice(0, 400) } catch {}
  console.log(`url: ${noQuery(page.url())}`)
  console.log(`error: ${why}`)
  for (const c of new Set(consoleErrors.slice(-20))) console.log(`console: ${c}`)
  for (const f of new Set(failures.slice(-20))) console.log(`failed: ${f}`)
  if (text) console.log(`page: ${password ? text.replaceAll(password, '***') : text}`)
  try {
    mkdirSync(shots, { recursive: true })
    const shot = join(shots, `signin-${Date.now()}.png`)
    await page.screenshot({ path: shot, fullPage: true })
    console.log(`screenshot: ${shot}`)
  } catch {}
  await browser.close()
  process.exit(1)
}

// An identity provider's error: an AADSTS code on the page, or error= on the url.
async function providerError() {
  const u = new URL(page.url())
  if (u.searchParams.get('error')) return `${u.searchParams.get('error')}: ${u.searchParams.get('error_description') ?? ''}`.trim()
  const body = await page.locator('body').innerText({ timeout: 1000 }).catch(() => '')
  const m = body.match(/AADSTS\d+[^\n]*/)
  return m ? m[0] : null
}

// The read step: the trace page and its first /api/ call, a 500 (a backend still scaling from zero) reloaded.
async function readPage() {
  deadline = Date.now() + seconds * 1000
  const target = new URL(read, origin).toString()
  const isResource = (c) => c.endsWith(' 200') && c.split(' ')[1].toLowerCase().includes(resource)
  // Calls asked for (requests) and answered (responses, or failures); asked counts the requests, so a slow call is
  // still one.
  let calls = []
  let asked = 0
  const api = (u) => { const x = new URL(u); const p = x.pathname.replace(/\/$/, ''); return x.origin === origin && p.startsWith('/api/') && p !== '/api/me' ? p : null }
  page.on('request', (q) => { if (api(q.url())) asked++ })
  let hit = null
  page.on('response', (r) => {
    const p = api(r.url())
    if (!p) return
    const c = `${r.request().method()} ${p} ${r.status()}`
    calls.push(c)
    if (!hit && isResource(c)) hit = r.request()
  })
  page.on('requestfailed', (q) => { const p = api(q.url()); if (p) calls.push(`${q.method()} ${p} failed`) })
  while (true) {
    calls = []
    asked = 0
    const doc = await page.goto(target, { timeout: left() }).catch(() => null)
    const status = doc?.status() ?? 0
    const until = Date.now() + Math.min(15000, left())
    while (Date.now() < deadline && !calls.some(isResource) && (Date.now() < until || calls.length < asked)) await sleep(250)
    const ok = calls.find(isResource)
    if (status === 200 && ok) { step(`read ${read} ${status}: ${ok}`); await missRead(hit); await sendWrites(hit); return }
    // A server-rendered front end calls the API from its server, so the browser asks for no /api/ call at all.
    if (status === 200 && asked === 0) { step(`read ${read} ${status}: no /api/ call from the browser`); await sendWrites(null); return }
    if (Date.now() >= deadline) await fail(`read ${read} answered ${status}${calls.length ? `, then ${calls.join(', ')}` : ''}`)
  }
}

// The miss read (spec 27): the resource call again with /0, and its authorization header, expecting the 404 that the
// template logs at Information under the entity scope. The list itself logs at Debug, which a preview does not keep.
async function missRead(q) {
  const path = `${new URL(q.url()).pathname.replace(/\/$/, '')}/0`
  const auth = (await q.allHeaders()).authorization
  const r = await page.request.get(new URL(path, origin).toString(),
    { headers: auth ? { authorization: auth } : {}, timeout: left(), failOnStatusCode: false }).catch(() => null)
  const status = r?.status() ?? 0
  if (status !== 404) await fail(`miss read GET ${path} answered ${status}, not 404`)
  step(`miss ${path} 404`)
}

// The event proof's writes (spec 29): what publishes the event, signed in as the read was, under a trace the CLI can look up.
async function sendWrites(q) {
  if (!writes) return
  const auth = q ? (await q.allHeaders()).authorization : undefined
  const known = {}
  for (const { path, method = 'POST', body } of JSON.parse(readFileSync(writes, 'utf8'))) {
    const absent = [...path.matchAll(/\{(\w+)\}/g)].map((m) => m[1]).find((n) => known[n] === undefined)
    if (absent) await fail(`write ${method} ${path}: no earlier answer had '${absent}'`)
    const to = path.replace(/\{(\w+)\}/g, (_, n) => encodeURIComponent(known[n]))
    const headers = { traceparent: `00-${trace}-${randomBytes(8).toString('hex')}-01` }
    if (auth) headers.authorization = auth
    if (body !== undefined) headers['content-type'] = 'application/json'
    const r = await page.request.fetch(new URL(to, origin).toString(),
      { method, headers, data: body === undefined ? undefined : JSON.stringify(body), timeout: left(), failOnStatusCode: false }).catch(() => null)
    if (!r?.ok()) await fail(`write ${method} ${to} answered ${r?.status() ?? 0}`)
    step(`write ${method} ${to} ${r.status()}`)
    const answer = await r.json().catch(() => null)
    if (answer && typeof answer === 'object') for (const [n, v] of Object.entries(answer)) if (['string', 'number'].includes(typeof v)) known[n] = v
  }
}

// The pictures (spec 38). The preview keeps this page, whose tab holds the sign-in; the prototype gets its own context,
// with no network: it is a model's HTML and is self-contained by contract.
async function takeScreens() {
  // A job with no prototype (a `- Design: new` spec) has the app's side only.
  const own = await browser.newContext()
  await own.route((u) => !['file:', 'data:', 'blob:'].includes(u.protocol), (r) => r.abort())
  const sides = [['preview', page, (p) => new URL(p, origin).toString()],
    ['prototype', await own.newPage(), (p) => { const [file, hash] = p.split(/#(.*)/s); return pathToFileURL(resolve(prototype, file)).toString() + (hash ? `#${hash}` : '') }]].slice(0, prototype ? 2 : 1)
  for (const side of sides) {
    const busy = new Set()
    side.push(busy)
    side[1].on('request', (q) => { if (['fetch', 'xhr'].includes(q.resourceType())) busy.add(q) })
    for (const over of ['requestfinished', 'requestfailed']) side[1].on(over, (q) => busy.delete(q))
  }
  mkdirSync(shots, { recursive: true })
  for (const s of JSON.parse(readFileSync(screens, 'utf8'))) {
    for (const [side, p, address, busy] of sides) {
      const problem = (why) => console.log(`problem: ${s.name} ${side}: ${why}`)
      await p.setViewportSize({ width: s.width ?? 1280, height: 900 })
      await p.emulateMedia({ colorScheme: s.theme ?? null })
      // A second screen of the same file differs only by its fragment, which would not load the page afresh.
      await p.goto('about:blank').catch(() => {})
      busy.clear()
      const doc = await p.goto(address(s[side].path), { timeout: 30000 }).catch((e) => { problem(String(e.message).split('\n')[0]); return null })
      if (side === 'preview' && doc && !doc.ok()) problem(`${s[side].path} answered ${doc.status()}`)
      await p.waitForLoadState('networkidle', { timeout: 10000 }).catch(() => {})
      let n = 0
      for (const step of s[side].do ?? []) {
        n++
        const why = await take(p, step)
        if (why) { problem(`step ${n}: ${why}`); break }
      }
      await settled(busy)
      const shot = join(shots, `${s.name}-${side}.png`)
      await p.screenshot({ path: shot, fullPage: true })
      console.log(`screen: ${shot}`)
    }
  }
}

// Until the page has had no request of its own under way for half a second, 10 s at most: a picture taken while a save still
// ran shows a spinner and none of what was added (spec 43). The load state cannot say it: it is reached once per load.
async function settled(busy) {
  for (let quiet = Date.now(), until = Date.now() + 10000; Date.now() < until && Date.now() - quiet < 500;) {
    if (busy.size) quiet = Date.now()
    await sleep(100)
  }
}

// One step of a screen; why it could not be taken, or null.
async function take(p, step) {
  if (step.press) { await p.keyboard.press(step.press).catch(() => {}); return null }
  const name = step.click ?? step.fill
  const exact = { name, exact: true }
  const failedTo = (e) => `could not ${step.click ? 'click' : 'fill'} '${name}': ${String(e.message).split('\n')[0]}`
  const wanted = step.click
    ? [...['button', 'link', 'tab', 'menuitem', 'option', 'checkbox', 'switch', 'radio'].map((r) => p.getByRole(r, exact)), p.getByLabel(name, { exact: true }), p.getByText(name, { exact: true })]
    : [p.getByLabel(name, { exact: true }), p.getByPlaceholder(name, { exact: true }), p.getByLabel(name)]
  // A web component's label points at the component, whose real input is inside it (FluentUI; J-063). A `*` marks required.
  const label = p.locator('label').filter({ hasText: new RegExp(`^\\s*${name.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')}\\s*\\*?\\s*$`) })
  const editable = 'input, textarea, select, [contenteditable]'
  for (const until = Date.now() + 5000; ;) {
    const ids = step.click ? [] : (await label.all()).map((l) => l.getAttribute('for', { timeout: 1000 }).catch(() => null))
    const fields = (await Promise.all(ids)).filter(Boolean).map((id) => p.locator(`[id=${JSON.stringify(id)}]`))
    let covered = false
    for (const w of [...wanted, ...fields]) {
      // The last one first: a dialog comes after the page it covers, and may have a button of the same name.
      for (const seen of (await w.filter({ visible: true }).all()).reverse()) {
        if (step.click) {
          if (await seen.click({ trial: true, timeout: 1000 }).then(() => true, () => false)) return await seen.click({ timeout: 5000 }).then(() => null, failedTo)
          covered = true
          continue
        }
        const box = (await seen.evaluate((e, css) => e.matches(css), editable).catch(() => false)) ? seen : seen.locator(editable).filter({ visible: true }).first()
        if (await box.count()) return await box.fill(step.with, { timeout: 5000 }).then(() => null, failedTo)
      }
    }
    if (Date.now() >= until) return covered ? `'${name}' is there but cannot be clicked: covered or disabled` : `nothing to ${step.click ? 'click' : 'fill'} named '${name}'`
    await sleep(250)
  }
}

if (!user) {
  try {
    if (screens) await takeScreens()
    else await readPage()
    await browser.close()
    process.exit(0)
  } catch (e) {
    await fail(String(e?.message ?? e).split('\n')[0])
  }
}

const visible = async (loc) => (await loc.count()) > 0 && (await loc.first().isVisible().catch(() => false))
const submit = async () => {
  const b = page.locator('button[type=submit], input[type=submit]').filter({ visible: true })
  if (await b.count()) await b.first().click()
  else await page.keyboard.press('Enter')
}

try {
  // A fresh container can take a while: reload until the app offers Sign in.
  const signIn = page.getByRole('button', { name: /^sign in$/i }).first()
  while (true) {
    await page.goto(url, { timeout: left() }).catch(() => {})
    if (await signIn.waitFor({ timeout: Math.min(15000, left()) }).then(() => true, () => false)) break
    if (Date.now() >= deadline) await fail('the front end never showed Sign in')
  }
  step('opened the front end; Sign in is showing')
  // The header's: a page may have a button of its own by that name (tagtodo, 2026-12-21).
  const inHeader = page.locator('header, [role=banner], .header').getByRole('button', { name: /^sign in$/i })
  await ((await inHeader.count()) > 0 ? inHeader.first() : signIn).click()
  step('clicked Sign in')

  // The provider's form, page by page, until the browser is back on the front end.
  let userDone = false, passwordDone = false, kmsi = false
  while (true) {
    if (Date.now() >= deadline) await fail(`timed out after ${seconds}s on the identity provider`)
    const err = await providerError()
    if (err) await fail(err)
    if (new URL(page.url()).origin === origin && (userDone || passwordDone)) break
    const userBox = page.locator('input[type=email], input[name=loginfmt], input[name=username], input[autocomplete=username]').filter({ visible: true })
    const pwBox = page.locator('input[type=password]').filter({ visible: true })
    if (!userDone && await visible(userBox)) {
      await userBox.first().fill(user)
      userDone = true
      step(`entered the user on ${noQuery(page.url())}`)
      if (!(await visible(pwBox))) { await submit(); await sleep(1000); continue }
    }
    if (!passwordDone && await visible(pwBox)) {
      await pwBox.first().fill(password)
      passwordDone = true
      step('entered the password')
      await submit()
      await sleep(1000)
      continue
    }
    // Entra's "Stay signed in?" interstitial.
    const no = page.getByRole('button', { name: /^no$/i })
    if (!kmsi && passwordDone && await visible(no)) { await no.first().click(); kmsi = true; step('answered Stay signed in: No'); continue }
    await sleep(500)
  }
  step(`back on the front end at ${noQuery(page.url())}`)

  // Signed in: the header shows Sign out, and the app's own /api/me answered 200.
  const signOut = page.getByRole('button', { name: /^sign out$/i })
  const failed = page.getByText(/sign-in did not complete/i)
  while (true) {
    if (await visible(failed)) await fail(`the app says sign-in did not complete`)
    if (await visible(signOut)) break
    if (Date.now() >= deadline) await fail('back on the front end, but Sign out never showed')
    await sleep(500)
  }
  step('signed in: Sign out is showing')
  while (!me.includes(200)) {
    if (Date.now() >= deadline) await fail(`the app's GET /api/me answered ${me.length ? me.join(', ') : 'nothing'}, not 200`)
    await sleep(500)
  }
  step('/api/me answered 200')
  if (screens) {
    await takeScreens()
    await browser.close()
    process.exit(0)
  }
  if (read) await readPage()
  try {
    mkdirSync(shots, { recursive: true })
    const shot = join(shots, `signed-in-${Date.now()}.png`)
    await page.screenshot({ path: shot, fullPage: true })
    console.log(`screenshot: ${shot}`)
  } catch {}
  await browser.close()
  process.exit(0)
} catch (e) {
  await fail(String(e?.message ?? e).split('\n')[0])
}
