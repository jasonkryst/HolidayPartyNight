import { execFileSync } from 'node:child_process'
import { createHmac } from 'node:crypto'
import { expect, test, type Browser, type BrowserContext } from '@playwright/test'
import { address, SMALL_PHONE, watchErrors } from './support'

const USER = process.env.ADMIN_USERNAME ?? 'admin'
const PASSWORD = process.env.ADMIN_PASSWORD ?? ''
const PASS = 'helper-throwaway-pass'
const APP = process.env.E2E_APP // the app's container, when scripts/e2e.sh started it

test.skip(!PASSWORD, "set ADMIN_PASSWORD to the running app's admin password")

/** What an authenticator app shows, this many 30-second steps from now. */
async function appCode(secret: string, steps = 0): Promise<string> {
  const left = 30_000 - (Date.now() % 30_000)
  if (left < 3_000) await new Promise((r) => setTimeout(r, left + 100)) // don't straddle two steps
  const bits = [...secret].map((c) => 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567'.indexOf(c).toString(2).padStart(5, '0')).join('')
  const key = Buffer.from(bits.match(/.{8}/g)!.map((b) => parseInt(b, 2)))
  const counter = Buffer.alloc(8)
  counter.writeBigUInt64BE(BigInt(Math.floor(Date.now() / 30_000) + steps))
  const mac = createHmac('sha1', key).update(counter).digest()
  return String((mac.readUInt32BE(mac[19] & 15) & 0x7fffffff) % 1_000_000).padStart(6, '0')
}

// Every device gets its own address (see support.ts), so only the limits under test apply.
let home = 60
const device = (browser: Browser, options = {}) =>
  browser.newContext({ ...options, extraHTTPHeaders: { 'X-Forwarded-For': address(home++) } })
const post = (c: BrowserContext, path: string, data: object = {}) => c.request.post(`/api/admin${path}`, { data })
const me = async (c: BrowserContext) => (await c.request.get('/api/admin/me')).status()
const password = async (c: BrowserContext, username: string) => (await post(c, '/login', { username, password: PASS })).json()
const code = async (c: BrowserContext, value: string) => (await post(c, '/login/code', { code: value })).status()

/** The first admin, plus a new one for this test. */
async function helper(browser: Browser) {
  const owner = await device(browser)
  expect((await post(owner, '/login', { username: USER, password: PASSWORD })).status()).toBe(200)
  const name = `mfa-${Date.now()}`
  const { id } = await (await post(owner, '/users', { username: name, password: PASS })).json()
  return { owner, name, id, remove: async () => { await owner.request.delete(`/api/admin/users/${id}`); await owner.close() } }
}

/** Turns two-step on through the API. Uses the previous step's code, so the current one is still unused. */
async function turnOn(c: BrowserContext): Promise<{ secret: string; recoveryCodes: string[] }> {
  const { secret } = await (await post(c, '/mfa/setup', { password: PASS })).json()
  const res = await post(c, '/mfa/confirm', { code: await appCode(secret, -1) })
  expect(res.status()).toBe(200)
  return { secret, recoveryCodes: (await res.json()).recoveryCodes }
}

test('on a small phone: set it up, then sign in with a code and with a recovery code', async ({ browser }) => {
  const h = await helper(browser)
  const ctx = await device(browser, SMALL_PHONE)
  try {
    const page = await ctx.newPage()
    const signIn = async () => {
      await expect(page.getByRole('heading', { name: 'Admin login' })).toBeVisible()
      await page.getByLabel('Username').fill(h.name)
      await page.getByLabel('Password').fill(PASS)
      await page.getByRole('button', { name: 'Log in' }).click()
    }
    const fits = async () => expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(320)
    const logOut = async () => { await page.getByLabel(/Signed in as/).click(); await page.getByRole('button', { name: 'Log out' }).click() }
    await page.goto('/admin/users')
    await signIn() // no code asked: it's off
    await expect(page.getByText("It's off")).toBeVisible()
    const errors = watchErrors(page)

    await page.getByLabel('Your password').fill(PASS)
    await page.getByRole('button', { name: 'Set it up' }).click()
    await expect(page.getByRole('img', { name: 'QR code for your authenticator app' }).locator('svg')).toBeVisible()
    await fits()
    const secret = (await page.locator('.admin__secret').innerText()).replaceAll(' ', '')
    await page.getByLabel(/6-digit code/).fill(await appCode(secret, -1))
    await page.getByRole('button', { name: 'Turn it on' }).click()
    await expect(page.locator('.admin__codes li')).toHaveCount(10)
    await fits()
    const recovery = await page.locator('.admin__codes li').first().innerText()
    await page.getByRole('button', { name: "I've saved them" }).click()
    await expect(page.getByText('10 recovery codes left')).toBeVisible()
    await expect(page.getByRole('row').filter({ hasText: h.name })).toContainText('On')
    expect(errors).toEqual([])

    await logOut()
    await signIn()
    const field = page.getByLabel('Code', { exact: true })
    await expect(field).toHaveAttribute('inputmode', 'numeric')
    await expect(field).toHaveAttribute('autocomplete', 'one-time-code')
    await fits()
    await field.fill('000000')
    await page.getByRole('button', { name: 'Log in' }).click()
    await expect(page.getByRole('alert')).toContainText("didn't work")
    await field.fill(await appCode(secret))
    await page.getByRole('button', { name: 'Log in' }).click()
    await expect(page.getByRole('heading', { name: 'Admins', exact: true })).toBeVisible()

    await logOut()
    await signIn()
    await page.getByRole('button', { name: 'Use a recovery code' }).click()
    await page.getByLabel('Recovery code').fill(recovery.toLowerCase())
    await page.getByRole('button', { name: 'Log in' }).click()
    await expect(page.getByText('9 recovery codes left')).toBeVisible()
  } finally {
    await ctx.close()
    await h.remove()
  }
})

test('a password alone opens nothing, and codes work once', async ({ browser }) => {
  const h = await helper(browser)
  const [laptop, phone] = [await device(browser), await device(browser)]
  try {
    await password(laptop, h.name)
    await password(phone, h.name)
    expect((await post(laptop, '/mfa/setup', { password: 'wrong' })).status()).toBe(400)
    const { secret, recoveryCodes } = await turnOn(laptop)
    expect(await me(laptop)).toBe(200)
    expect(await me(phone)).toBe(401) // signed in without a code before it was on

    expect(await password(phone, h.name)).toEqual({ codeRequired: true })
    expect(await me(phone)).toBe(401)
    expect((await phone.request.get('/api/admin/users')).status()).toBe(401)
    // Nor when the pending cookie is passed off as the admin one.
    const pending = (await phone.cookies()).find((c) => c.name === 'northpole.admin.pending')!
    expect(pending.httpOnly).toBe(true)
    const forged = await phone.request.get('/api/admin/me', { headers: { Cookie: `northpole.admin=${pending.value}` } })
    expect(forged.status()).toBe(401)

    expect(await code(phone, await appCode(secret, -5))).toBe(401) // expired
    expect(await code(phone, await appCode(secret, 5))).toBe(401) // too early
    const current = await appCode(secret)
    // The same code twice at the same moment: one gets in.
    const both = await Promise.all([code(phone, current), code(phone, current)])
    expect(both.filter((s) => s === 200)).toHaveLength(1)
    expect(await me(phone)).toBe(200)

    const other = await device(browser)
    await password(other, h.name)
    expect(await code(other, current)).toBe(401) // reused
    expect(await code(other, recoveryCodes[0])).toBe(200)
    await password(other, h.name)
    expect(await code(other, recoveryCodes[0])).toBe(401) // reused
    // New recovery codes cancel the old ones.
    const fresh = await post(other, '/mfa/recovery-codes', { password: PASS, code: recoveryCodes[1] })
    expect(fresh.status()).toBe(200)
    await password(other, h.name)
    expect(await code(other, recoveryCodes[2])).toBe(401)

    // Turning it off needs both the password and a code.
    const { recoveryCodes: [first] } = await fresh.json()
    expect((await post(laptop, '/mfa/disable', { password: PASS, code: '000000' })).status()).toBe(400)
    expect((await post(laptop, '/mfa/disable', { password: 'wrong', code: first })).status()).toBe(400)
    expect((await post(laptop, '/mfa/disable', { password: PASS, code: first })).status()).toBe(204)
    expect(await password(other, h.name)).toEqual({ username: h.name })
    await other.close()
  } finally {
    await Promise.all([laptop, phone].map((c) => c.close()))
    await h.remove()
  }
})

test('guessing codes is limited per account, whatever the address, and another admin can reset it', async ({ browser }) => {
  const h = await helper(browser)
  const [c, guesser] = [await device(browser), await device(browser)]
  try {
    expect(await code(guesser, '123456')).toBe(410) // no password first
    await password(c, h.name)
    const { secret } = await turnOn(c)
    await password(guesser, h.name)
    const guesses = await Promise.all(Array.from({ length: 8 }, (_, i) =>
      guesser.request.post('/api/admin/login/code', { data: { code: 'not-a-code' }, headers: { 'X-Forwarded-For': address(200 + i) } })))
    expect(guesses.map((r) => r.status()).sort()).toEqual([401, 401, 401, 401, 401, 429, 429, 429])
    expect(await code(guesser, await appCode(secret))).toBe(429) // even the right code

    // Not your own that way; that needs a password and a code.
    const { id: ownId } = (await (await h.owner.request.get('/api/admin/users')).json()).find((u: { username: string }) => u.username === USER.toLowerCase())
    expect((await h.owner.request.delete(`/api/admin/users/${ownId}/mfa`)).status()).toBe(400)
    expect((await h.owner.request.delete(`/api/admin/users/${h.id}/mfa`)).status()).toBe(204)
    expect(await me(c)).toBe(401)
    expect(await code(guesser, await appCode(secret))).toBe(410)
    expect(await password(c, h.name)).toEqual({ username: h.name })
  } finally {
    await Promise.all([c, guesser].map((x) => x.close()))
    await h.remove()
  }
})

test("the server's command line can reset it for a sole admin", async ({ browser }) => {
  test.skip(!APP, 'needs the container that scripts/e2e.sh starts')
  const h = await helper(browser)
  const c = await device(browser)
  const run = (...args: string[]) => execFileSync('docker', ['exec', APP!, 'dotnet', 'NorthPole.Api.dll', 'reset-mfa', ...args], { encoding: 'utf8', stdio: 'pipe' })
  try {
    await password(c, h.name)
    await turnOn(c)
    expect(() => run('nobody-by-this-name')).toThrow()
    expect(run(h.name)).toContain('Two-step sign-in is off')
    expect(await me(c)).toBe(401)
    expect(await password(c, h.name)).toEqual({ username: h.name })
  } finally {
    await c.close()
    await h.remove()
  }
})
