import { expect, test, type APIRequestContext } from '@playwright/test'
import { SMALL_PHONE, startParty } from './support'

// The app believes X-Forwarded-For from the private network the tests run on, as it does from the
// real reverse proxy. Each test is its own household, so it can't use up another test's limits.
const from = (ip: string) => ({ headers: { 'X-Forwarded-For': ip } })
const statuses = async (request: APIRequestContext, ip: string, paths: string[]) =>
  (await Promise.all(paths.map((p) => request.get(p, from(ip))))).map((r) => r.status())
const count = (all: number[], status: number) => all.filter((s) => s === status).length
const wrongCodes = (n: number) => Array.from({ length: n }, (_, i) => `/api/rooms/00${String(i).padStart(2, '0')}`) // codes are letters only

test('ten phones on one Wi-Fi: a minute of joining and switching themes is never refused', async ({ browser, request }) => {
  const party = await startParty(browser)
  try {
    const phone = [
      ...Array(15).fill(`/api/rooms/${party.code}`), // the join page checks every 4 seconds
      ...['christmas', 'party-night'].flatMap((e) => [`/api/editions/${e}`, `/api/ticker-facts?edition=${e}`, `/api/ticker-interviews?edition=${e}`]),
      '/api/stats/profile/00000000-0000-4000-8000-000000000000', '/api/game-popularity',
    ]
    const all = await statuses(request, '203.0.113.10', Array(10).fill(phone).flat())
    expect(count(all, 200)).toBe(all.length)
  } finally {
    for (const c of party.contexts) await c.close()
  }
})

test('guessing room codes is still limited, even all at once', async ({ browser, request }) => {
  const party = await startParty(browser)
  try {
    const guesses = await statuses(request, '203.0.113.20', wrongCodes(90))
    expect(count(guesses, 404)).toBe(60)
    expect(count(guesses, 429)).toBe(30)
    // After that a right code is refused too, so a guesser learns nothing...
    expect(await statuses(request, '203.0.113.20', [`/api/rooms/${party.code}`])).toEqual([429])
    // ...while content still loads there, and other homes can join.
    expect(await statuses(request, '203.0.113.20', ['/api/editions/christmas'])).toEqual([200])
    expect(await statuses(request, '203.0.113.21', [`/api/rooms/${party.code}`])).toEqual([200])
  } finally {
    for (const c of party.contexts) await c.close()
  }
})

test('changing IPv6 address inside one home network does not reset the limit', async ({ request }) => {
  const codes = wrongCodes(70)
  const all = await Promise.all(codes.map(async (c, i) => (await request.get(c, from(`2001:db8:1:2::${i + 1}`))).status()))
  expect(count(all, 404)).toBe(60)
  expect(await statuses(request, '2001:db8:1:3::1', ['/api/rooms/0000'])).toEqual([404]) // next door
})

test('the Hall of Fame and player records have a limit', async ({ request }) => {
  const all = await statuses(request, '203.0.113.30', Array(65).fill('/api/hall-of-fame'))
  expect(count(all, 200)).toBe(60)
  expect(count(all, 429)).toBe(5)
})

test('a refused phone says it is still trying, then gets in by itself', async ({ browser }) => {
  const party = await startParty(browser)
  try {
    const ctx = await browser.newContext(SMALL_PHONE)
    party.contexts.push(ctx)
    const phone = await ctx.newPage()
    await phone.route(`**/api/rooms/${party.code}`, (r) => r.fulfill({ status: 429 }), { times: 1 })
    await phone.goto(`/join/${party.code}`)
    await expect(phone.getByRole('heading', { name: 'Still trying…' })).toBeVisible()
    await expect(phone.locator('#name')).toBeVisible()
    await phone.goto('/join/0000')
    await expect(phone.getByRole('heading', { name: 'Hmm, no party here' })).toBeVisible()
  } finally {
    for (const c of party.contexts) await c.close()
  }
})
