import { expect, test, type Browser, type BrowserContext } from '@playwright/test'
import { address } from './support'

const USER = process.env.ADMIN_USERNAME ?? 'admin'
const PASSWORD = process.env.ADMIN_PASSWORD ?? ''
const FIRST = 'first-throwaway-pass'
const SECOND = 'second-throwaway-pass'

// Its own address (see support.ts), so these logins don't use up the other tests' limit.
const device = (browser: Browser, ip: string) => browser.newContext({ extraHTTPHeaders: { 'X-Forwarded-For': ip } })
const login = async (c: BrowserContext, username: string, password: string) =>
  (await c.request.post('/api/admin/login', { data: { username, password } })).status()
const me = async (c: BrowserContext) => (await c.request.get('/api/admin/me')).status()

test.skip(!PASSWORD, "set ADMIN_PASSWORD to the running app's admin password")

test('changing a password signs out other devices, and removing an admin signs them out', async ({ browser }) => {
  const [owner, laptop, phone] = await Promise.all([1, 2, 3].map((n) => device(browser, address(40 + n))))
  const name = `helper-${Date.now()}`
  expect(await login(owner, USER, PASSWORD)).toBe(200)
  const { id } = await (await owner.request.post('/api/admin/users', { data: { username: name, password: FIRST } })).json()
  try {
    expect(await login(laptop, name, FIRST)).toBe(200)
    expect(await login(phone, name, FIRST)).toBe(200)

    // A wrong current password changes nothing.
    const change = (currentPassword: string) => laptop.request.post('/api/admin/users/me/password', { data: { currentPassword, newPassword: SECOND } })
    expect((await change('not-the-password')).status()).toBe(400)
    expect(await me(phone)).toBe(200)

    // The phone is on an admin page when the laptop changes the password.
    const page = await phone.newPage()
    await page.goto('/admin/rooms')
    await expect(page.getByRole('heading', { name: 'Live parties' })).toBeVisible()
    expect((await change(FIRST)).status()).toBe(204)
    expect(await me(laptop)).toBe(200)
    expect(await me(phone)).toBe(401)
    await expect(page.getByRole('heading', { name: 'Admin login' })).toBeVisible()
    expect(await login(phone, name, FIRST)).toBe(401)
    expect(await login(phone, name, SECOND)).toBe(200)
    expect(await me(owner)).toBe(200) // other admins are unaffected

    expect((await owner.request.delete(`/api/admin/users/${id}`)).status()).toBe(204)
    expect(await me(laptop)).toBe(401)
    expect(await me(phone)).toBe(401)
    // A removed admin can't change anything either.
    expect((await phone.request.put('/api/admin/settings/host-pin', { data: { pin: '' } })).status()).toBe(401)
  } finally {
    await owner.request.delete(`/api/admin/users/${id}`)
    await Promise.all([owner, laptop, phone].map((c) => c.close()))
  }
})

test('guessing the current password is limited', async ({ browser }) => {
  const c = await device(browser, address(50))
  expect(await login(c, USER, PASSWORD)).toBe(200)
  const tries = await Promise.all(Array.from({ length: 12 }, () =>
    c.request.post('/api/admin/users/me/password', { data: { currentPassword: 'wrong', newPassword: SECOND } })))
  expect(tries.filter((r) => r.status() === 429).length).toBe(3) // 10 a minute, one used by the login
  await c.close()
})

test('wrong passwords are limited per username, and cannot lock out a browser that has signed in before', async ({ browser }) => {
  const [owner, laptop, stranger] = await Promise.all([51, 52, 53].map((n) => device(browser, address(n))))
  const name = `locked-${Date.now()}`
  expect(await login(owner, USER, PASSWORD)).toBe(200)
  const { id } = await (await owner.request.post('/api/admin/users', { data: { username: name, password: FIRST } })).json()
  try {
    expect(await login(laptop, name, FIRST)).toBe(200)
    expect((await laptop.request.post('/api/admin/logout')).status()).toBe(204)

    // Twelve guesses at once, each from its own address: the same answers for a real name and a made-up one.
    const guess = async (username: string, from: number) => (await Promise.all(Array.from({ length: 12 }, async (_, i) => {
      const r = await stranger.request.post('/api/admin/login', { data: { username, password: 'wrong' }, headers: { 'X-Forwarded-For': address(from + i) } })
      return `${r.status()} ${await r.text()}`
    }))).sort()
    const real = await guess(name, 100)
    expect(real.map((r) => r.slice(0, 3))).toEqual([...Array(10).fill('401'), '429', '429'])
    expect(await guess(`nobody-${Date.now()}`, 120)).toEqual(real)

    // Even the right password is refused there now, and the login page says what to do.
    const page = await stranger.newPage()
    await page.goto('/admin')
    await page.getByLabel('Username').fill(name)
    await page.getByLabel('Password').fill(FIRST)
    await page.getByRole('button', { name: 'Log in' }).click()
    await expect(page.getByRole('alert')).toContainText("use a browser you've signed in with before")

    // The admin's own laptop isn't affected, and signing in there doesn't let the stranger back in.
    expect(await login(laptop, name, 'a typo')).toBe(401)
    expect(await login(laptop, name, FIRST)).toBe(200)
    expect(await login(stranger, name, FIRST)).toBe(429)
    // Nor is anyone else's account.
    expect(await login(owner, USER, PASSWORD)).toBe(200)
  } finally {
    await owner.request.delete(`/api/admin/users/${id}`)
    await Promise.all([owner, laptop, stranger].map((c) => c.close()))
  }
})
