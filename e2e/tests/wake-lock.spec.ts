import { expect, test, type Browser, type Page } from '@playwright/test'
import { PHONE, TV, watchErrors } from './support'

// #63: screens stay awake (Screen Wake Lock), and the app is installable (web-app manifest).

type Fake = { requests: number; active: number; mode: 'ok' | 'refuse' | 'missing' }

/**
 * A stand-in for navigator.wakeLock that counts requests and live locks, plus a switch for page
 * visibility. Like a real browser, hiding the page releases every lock.
 */
function fakeWakeLock(mode: Fake['mode']) {
  const state = { requests: 0, active: 0, mode, hidden: false }
  const live: { released: boolean }[] = []
  ;(window as unknown as { __wl: typeof state }).__wl = state
  Object.defineProperty(Document.prototype, 'visibilityState', { configurable: true, get: () => (state.hidden ? 'hidden' : 'visible') })
  if (mode === 'missing') {
    Object.defineProperty(navigator, 'wakeLock', { configurable: true, value: undefined })
  } else {
    Object.defineProperty(navigator, 'wakeLock', {
      configurable: true,
      value: {
        request: async () => {
          state.requests++
          if (state.mode === 'refuse') throw new DOMException('Battery saver is on', 'NotAllowedError')
          const s = {
            released: false,
            addEventListener() {},
            async release() { if (!s.released) { s.released = true; state.active-- } },
          }
          live.push(s)
          state.active++
          return s
        },
      },
    })
  }
  ;(window as unknown as { __hide: (h: boolean) => void }).__hide = (h: boolean) => {
    state.hidden = h
    if (h) for (const s of live) if (!s.released) { s.released = true; state.active-- }
    document.dispatchEvent(new Event('visibilitychange'))
  }
}

const wl = (page: Page) => page.evaluate(() => (window as unknown as { __wl: Fake }).__wl)
const hide = (page: Page, hidden: boolean) => page.evaluate((h) => (window as unknown as { __hide: (h: boolean) => void }).__hide(h), hidden)

async function tvWith(browser: Browser, mode: Fake['mode'], errors: string[]) {
  const ctx = await browser.newContext(TV)
  const tv = await ctx.newPage()
  watchErrors(tv, errors)
  await tv.addInitScript(fakeWakeLock, mode)
  await tv.goto('/host')
  await tv.getByRole('button', { name: 'Start a party' }).click()
  await expect(tv.locator('.lobby__codevalue')).toHaveText(/^[A-Z]{4}$/)
  return { ctx, tv, code: (await tv.locator('.lobby__codevalue').innerText()).trim() }
}

async function phoneWith(browser: Browser, code: string, name: string, mode: Fake['mode'], errors: string[]) {
  const ctx = await browser.newContext(PHONE)
  const phone = await ctx.newPage()
  watchErrors(phone, errors)
  await phone.addInitScript(fakeWakeLock, mode)
  await phone.goto(`/join/${code}`)
  await phone.locator('#name').fill(name)
  await phone.getByRole('button', { name: 'Join the party' }).click()
  await expect(phone.getByRole('banner')).toContainText(name)
  return { ctx, phone }
}

test('the TV stays awake while the party is open, and asks again after being hidden', async ({ browser }) => {
  const errors: string[] = []
  const { ctx, tv } = await tvWith(browser, 'ok', errors)
  try {
    await expect.poll(async () => (await wl(tv)).active).toBe(1)
    await hide(tv, true)
    expect((await wl(tv)).active).toBe(0)
    await hide(tv, false)
    await expect.poll(async () => (await wl(tv)).active).toBe(1)
    // Still only ever one lock at a time.
    expect((await wl(tv)).requests).toBe(2)
    expect(errors).toEqual([])
  } finally {
    await ctx.close()
  }
})

test('a phone stays awake from the first game to the podium, and may sleep in the lobby', async ({ browser }) => {
  const errors: string[] = []
  const { ctx, tv, code } = await tvWith(browser, 'ok', errors)
  const contexts = [ctx]
  try {
    const { ctx: c1, phone: host } = await phoneWith(browser, code, 'Hal', 'ok', errors)
    const { ctx: c2 } = await phoneWith(browser, code, 'Bo', 'ok', errors)
    contexts.push(c1, c2)
    host.on('dialog', (d) => d.accept())
    // Lobby: no lock.
    expect((await wl(host)).active).toBe(0)

    await host.getByRole('button', { name: /Start the party/ }).click()
    await expect(tv.locator('.intro')).toBeVisible()
    await expect.poll(async () => (await wl(host)).active).toBe(1)

    // Locked phone, unlocked again mid-game: the lock comes back.
    await hide(host, true)
    await hide(host, false)
    await expect.poll(async () => (await wl(host)).active).toBe(1)

    // Back in the lobby for another round: released.
    await host.getByRole('contentinfo').getByRole('button', { name: 'End party' }).click()
    await host.getByRole('button', { name: 'Play again' }).click()
    await expect(host.locator('.phone--lobby')).toBeVisible()
    await expect.poll(async () => (await wl(host)).active).toBe(0)
    expect(errors).toEqual([])
  } finally {
    for (const c of contexts) await c.close()
  }
})

for (const mode of ['refuse', 'missing'] as const) {
  test(`a browser that ${mode === 'refuse' ? 'refuses a wake lock' : 'has no wake lock'} still runs the party`, async ({ browser }) => {
    const errors: string[] = []
    const { ctx, tv, code } = await tvWith(browser, mode, errors)
    const contexts = [ctx]
    try {
      const { ctx: c1, phone } = await phoneWith(browser, code, 'Hal', mode, errors)
      await phoneWith(browser, code, 'Bo', mode, errors).then((p) => contexts.push(p.ctx))
      contexts.push(c1)
      await phone.getByRole('button', { name: /Start the party/ }).click()
      await expect(tv.locator('.intro')).toBeVisible()
      await expect(phone.locator('.phone--roundintro')).toBeVisible()
      const state = await wl(phone)
      expect(state.active).toBe(0)
      if (mode === 'refuse') expect(state.requests).toBeGreaterThan(0)
      expect(errors).toEqual([])
    } finally {
      for (const c of contexts) await c.close()
    }
  })
}

test('the app is installable: a manifest with its icons, all served by the app itself', async ({ page, request }) => {
  await page.goto('/')
  const href = await page.locator('link[rel="manifest"]').getAttribute('href')
  expect(href).toBe('/manifest.webmanifest')
  await expect(page.locator('link[rel="apple-touch-icon"]')).toHaveAttribute('href', '/apple-touch-icon.png')

  const res = await request.get(href!)
  expect(res.status()).toBe(200)
  expect(res.headers()['content-type']).toMatch(/application\/manifest\+json|application\/json/)
  expect(res.headers()['cache-control']).toBe('no-cache')
  const manifest = await res.json()
  expect(manifest).toMatchObject({ name: 'Holiday Party Night', short_name: 'Party Night', start_url: '/', scope: '/', display: 'standalone' })
  const sizes = manifest.icons.map((i: { sizes: string }) => i.sizes)
  expect(sizes).toEqual(expect.arrayContaining(['192x192', '512x512']))
  expect(manifest.icons.some((i: { purpose: string }) => i.purpose === 'maskable')).toBe(true)
  for (const icon of [...manifest.icons, { src: '/apple-touch-icon.png', type: 'image/png' }]) {
    // Same origin only: the CSP allows nothing else.
    expect(icon.src).toMatch(/^\/[a-z0-9-]+\.(png|svg)$/)
    const r = await request.get(icon.src)
    expect(r.status(), icon.src).toBe(200)
    expect(r.headers()['content-type'], icon.src).toContain(icon.type)
  }
})

test('the manifest is not a way to load anything else', async ({ request }) => {
  // Negative: near-miss paths aren't served as files, and the app's fallback never returns a manifest.
  for (const path of ['/manifest.json', '/manifest.webmanifest/../../etc/passwd', '/icon-999.png']) {
    const r = await request.get(path)
    expect(r.headers()['content-type'] ?? '', path).not.toMatch(/manifest\+json|image\/png/)
  }
})
