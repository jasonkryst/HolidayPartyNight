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
