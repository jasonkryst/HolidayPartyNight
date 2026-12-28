import { execFileSync } from 'node:child_process'
import { randomUUID } from 'node:crypto'
import { expect, test, type Page } from '@playwright/test'
import { joinPhone, PHONE, playOnly, SMALL_PHONE, startParty, watchErrors } from './support'

// Set when scripts/e2e.sh started the containers.
const APP = process.env.E2E_APP
const DB = process.env.E2E_DB
const docker = (...args: string[]) => execFileSync('docker', args, { encoding: 'utf8', stdio: 'pipe' })
const sql = (q: string) => docker('exec', DB!, 'psql', '-U', 'northpole', '-d', 'northpole', '-v', 'ON_ERROR_STOP=1', '-At', '-c', q).trim()
const profile = (p: Page) => p.evaluate(() => localStorage.getItem('np.profileId')!)
const open = (p: Page) => p.getByRole('button', { name: /See my record/ }).click()

/** A finished party in the history, with one Quick Quiz round. */
function pastParty(day: number, players: { profile: string; name: string; points: number }[]) {
  const game = randomUUID()
  const at = `2026-11-${String(day).padStart(2, '0')}T18:00:00Z`
  const seats = players.map((p) => ({ ...p, id: randomUUID(), rank: players.filter((o) => o.points > p.points).length + 1 }))
  sql(`INSERT INTO games ("Id","RoomCode","Status","Playlist","Pace","Edition","StartedAt","EndedAt") VALUES ('${game}','PAST','finished','{reindeer-quiz}','normal','party-night','${at}','${at}');
    INSERT INTO game_rounds ("GameId","RoundIndex","GameType","StartedAt","EndedAt") VALUES ('${game}',0,'reindeer-quiz','${at}','${at}');
    ${seats.map((s) => `INSERT INTO game_players ("GameId","PlayerId","Name","Avatar","Score","ProfileId","Rank","JoinedAt") VALUES ('${game}','${s.id}','${s.name}','balloon',${s.points},'${s.profile}',${s.rank},'${at}');
    INSERT INTO score_events ("GameId","PlayerId","RoundIndex","GameType","Points","Reason","At") VALUES ('${game}','${s.id}',0,'reindeer-quiz',${s.points},'correct','${at}');`).join('\n')}`)
}

test('My record: from a real party, through a server restart, to the home page', async ({ browser }) => {
  test.skip(!APP || !DB, 'needs the containers from scripts/e2e.sh')
  test.setTimeout(150_000)
  const party = await startParty(browser)
  try {
    const host = await joinPhone(browser, party, 'Hal', SMALL_PHONE)
    const bo = await joinPhone(browser, party, 'Bo', SMALL_PHONE)
    host.on('dialog', (d) => d.accept())
    await expect(host.getByRole('button', { name: /See my record/ })).toHaveCount(0) // nothing to show yet
    await host.getByRole('radio', { name: /Party Night/ }).click()
    await playOnly(host, 'Countdown Freeze')
    await host.getByRole('button', { name: /Start the party/ }).click()
    await host.getByRole('button', { name: 'Next', exact: true }).click()
    await expect(bo.getByRole('button', { name: 'START' })).toBeVisible()

    // The server restarts mid-game, and the game is played again from the start.
    docker('restart', APP!)
    await expect(bo.getByRole('heading', { name: 'Countdown Freeze' })).toBeVisible({ timeout: 45_000 })
    await expect(async () => {
      if (await host.getByRole('button', { name: 'Next', exact: true }).isVisible()) await host.getByRole('button', { name: 'Next', exact: true }).click()
      await expect(bo.getByRole('button', { name: 'START' })).toBeVisible({ timeout: 3000 })
    }).toPass({ timeout: 45_000 })
    await host.getByRole('button', { name: 'End party' }).click()

    const card = bo.getByRole('complementary', { name: 'Your party record' })
    await expect(card).toBeVisible({ timeout: 20_000 })
    const id = await profile(bo)
    // One round in the history, not two, and it's closed.
    expect(sql(`SELECT count(*), count(r."EndedAt") FROM game_rounds r JOIN game_players p ON p."GameId" = r."GameId" WHERE p."ProfileId" = '${id}'`)).toBe('1|1')
    expect(docker('logs', APP!)).not.toContain('Failed to record game history')

    // The record opens over the party, and the id is only ever sent in a header.
    const urls: string[] = []
    bo.on('request', (r) => urls.push(r.url()))
    await open(bo)
    const page = bo.getByRole('dialog') // its title follows the theme: the party's, or today's on the home page
    await expect(page.getByRole('listitem').filter({ hasText: 'Countdown Freeze' }).first()).toContainText('1 play')
    expect(await page.evaluate((e) => e.scrollWidth - e.clientWidth)).toBeLessThanOrEqual(0)
    await expect(page).not.toContainText(id)
    await page.getByRole('button', { name: 'Close' }).click()
    await expect(page).toHaveCount(0)
    await open(bo)
    await bo.keyboard.press('Escape')
    await expect(page).toHaveCount(0)
    expect(urls.filter((u) => u.includes('/api/stats'))).toEqual([]) // loaded once, then kept

    // Three past parties with Hal, and one of Hal's that Bo wasn't at.
    const hal = await profile(host)
    for (const day of [1, 2, 3]) pastParty(day, [{ profile: id, name: 'Bo', points: 500 }, { profile: hal, name: 'Hal', points: 800 }])
    pastParty(4, [{ profile: hal, name: 'Hal', points: 9 }])
    bo.on('request', (r) => { if (r.url().includes('/api/stats')) expect(r.url()).not.toContain(id) })
    await bo.goto('/')
    await open(bo)
    const quiz = page.getByRole('listitem').filter({ hasText: 'Quick Quiz' }).first()
    await expect(quiz).toContainText('3 plays · average 500 · best 500')
    await expect(quiz).toContainText('2nd of 2')
    await expect(page).not.toContainText('Hal')
    await expect(page.getByText('Recent parties')).toBeVisible()
    expect(await page.evaluate((e) => e.scrollWidth - e.clientWidth)).toBeLessThanOrEqual(0)
  } finally {
    for (const c of party.contexts) await c.close()
  }
})

test('My record: a new phone asks for nothing, and a bad id is refused', async ({ browser, request }) => {
  const ctx = await browser.newContext(PHONE)
  try {
    const page = await ctx.newPage()
    const errors = watchErrors(page)
    const urls: string[] = []
    page.on('request', (r) => urls.push(r.url()))
    await page.goto('/')
    await expect(page.getByRole('button', { name: 'Join the party' })).toBeVisible()
    await page.waitForLoadState('networkidle')
    expect(urls.filter((u) => u.includes('/api/stats'))).toEqual([])
    await expect(page.getByRole('button', { name: /See my record/ })).toHaveCount(0)
    expect(await page.evaluate(() => localStorage.getItem('np.profileId'))).toBeNull()
    expect(errors).toEqual([])
  } finally {
    await ctx.close()
  }
  const ask = (headers?: Record<string, string>) => request.get('/api/stats/me', { headers })
  expect((await ask()).status()).toBe(400)
  const bad = await ask({ 'X-Profile-Id': 'secret-typo' })
  expect(bad.status()).toBe(400)
  expect(await bad.text()).not.toContain('secret-typo')
  const unknown = await ask({ 'X-Profile-Id': randomUUID() })
  expect((await unknown.json()).parties).toBe(0)
  expect(unknown.headers()['cache-control']).toContain('no-store')
})

const seatsOf = (id: string) => sql(`SELECT count(*) FROM game_players WHERE "ProfileId" = '${id}'`)
const named = (name: string) => sql(`SELECT count(*) FROM game_players WHERE "Name" = '${name}'`)

test('Delete my record: the person goes, the parties and everyone else stay', async ({ browser, request }) => {
  test.skip(!APP || !DB, 'needs the containers from scripts/e2e.sh')
  const [zed, hal] = [randomUUID(), randomUUID()]
  for (const day of [5, 6, 7]) pastParty(day, [{ profile: zed, name: 'Zebedee', points: 900_000 }, { profile: hal, name: 'Halina', points: 800_000 }])
  const record = async (id: string) => (await request.get('/api/stats/me', { headers: { 'X-Profile-Id': id } })).json()
  const remove = (headers?: Record<string, string>) => request.delete('/api/stats/me', { headers })
  const fame = async () => (await request.get('/api/hall-of-fame')).json()
  const before = await record(hal)
  expect(JSON.stringify((await fame()).best)).toContain('Zebedee')

  // Nobody can delete by guessing, or by leaving the id out.
  expect((await remove()).status()).toBe(400)
  expect((await remove({ 'X-Profile-Id': 'nonsense' })).status()).toBe(400)
  expect((await remove({ 'X-Profile-Id': randomUUID() })).status()).toBe(204)
  expect(named('Zebedee')).toBe('3')

  const ctx = await browser.newContext(SMALL_PHONE)
  try {
    const phone = await ctx.newPage()
    await phone.goto('/')
    await phone.evaluate((id) => {
      localStorage.setItem('np.profileId', id)
      localStorage.setItem('np.profile', JSON.stringify({ name: 'Zebedee', avatar: 'balloon' }))
      localStorage.setItem('np.player.PAST', JSON.stringify({ token: 'x', name: 'Zebedee', avatar: 'balloon' }))
    }, zed)
    await phone.reload()
    await open(phone)
    const page = phone.getByRole('dialog')
    await page.getByRole('button', { name: 'Delete my record' }).click()
    await expect(page).toContainText('your results from 3 parties')
    await page.getByRole('button', { name: 'Keep it' }).click()
    expect(named('Zebedee')).toBe('3')

    // No connection: it says so, and nothing is forgotten.
    await phone.route('**/api/stats/me', (r) => r.abort())
    await page.getByRole('button', { name: 'Delete my record' }).click()
    await page.getByRole('button', { name: 'Delete it' }).click()
    await expect(page.getByRole('alert')).toContainText('nothing was deleted')
    expect(await profile(phone)).toBe(zed)
    await phone.unroute('**/api/stats/me')

    await page.getByRole('button', { name: 'Delete it' }).click()
    await expect(phone.getByRole('status')).toContainText('Your record is deleted')
    await expect(page).toHaveCount(0)
    expect(await phone.evaluate(() => Object.keys(localStorage).filter((k) => /profile|player/.test(k)))).toEqual([])
    await phone.reload()
    await expect(phone.getByRole('button', { name: 'Join the party' })).toBeVisible()
    await expect(phone.getByRole('button', { name: /See my record/ })).toHaveCount(0)
  } finally {
    await ctx.close()
  }
  expect([seatsOf(zed), named('Zebedee')]).toEqual(['0', '0'])
  expect((await record(zed)).parties).toBe(0)
  const after = await fame()
  expect(JSON.stringify(after)).not.toContain('Zebedee')
  expect(JSON.stringify([after.best, after.champions, after.legends])).not.toContain('Former player')
  expect(JSON.stringify(after.best)).toContain('Halina')
  // Second place is still second place.
  const now = await record(hal)
  expect([now.parties, now.wins, now.podiums, now.points, now.recent]).toEqual([before.parties, before.wins, before.podiums, before.points, before.recent])
  expect(docker('logs', APP!)).not.toContain(zed)
})

test('Delete my record during a party: they play on as a new player', async ({ browser }) => {
  test.skip(!APP || !DB, 'needs the containers from scripts/e2e.sh')
  test.setTimeout(120_000)
  const party = await startParty(browser)
  try {
    const host = await joinPhone(browser, party, 'Hal', SMALL_PHONE)
    host.on('dialog', (d) => d.accept())
    const bo = await joinPhone(browser, party, 'Quentin', SMALL_PHONE)
    const old = await profile(bo)
    pastParty(8, [{ profile: old, name: 'Quentin', points: 5 }])
    await bo.reload()
    const erase = async () => {
      await open(bo)
      await bo.getByRole('button', { name: 'Delete my record' }).click()
      await bo.getByRole('button', { name: 'Delete it' }).click()
      await expect(bo.getByText('Your record is deleted')).toBeVisible()
    }

    // In the lobby: the past goes, the seat stays, and a reload still finds it.
    await erase()
    const fresh = await profile(bo)
    expect(fresh).not.toBe(old)
    expect([seatsOf(old), named('Quentin')]).toEqual(['0', '0'])
    await bo.reload()
    await expect(bo.getByRole('banner')).toContainText('Quentin')

    await host.getByRole('radio', { name: /Party Night/ }).click()
    await playOnly(host, 'Countdown Freeze')
    await host.getByRole('button', { name: /Start the party/ }).click()
    await host.getByRole('button', { name: 'Next', exact: true }).click()
    await expect(bo.getByRole('button', { name: 'START' })).toBeVisible()
    await host.getByRole('button', { name: 'End party' }).click()
    await expect(bo.getByRole('button', { name: /See my record/ })).toBeVisible({ timeout: 20_000 })
    expect([seatsOf(fresh), named('Quentin')]).toEqual(['1', '1']) // this party is the new record

    // On the end screen: this party is in the past too, and the next id doesn't pick it up again.
    await erase()
    await bo.reload()
    await expect(bo.getByRole('banner')).toContainText('Quentin')
    const last = await profile(bo)
    expect(last).not.toBe(fresh)
    await bo.waitForTimeout(1000)
    expect([seatsOf(fresh), seatsOf(last), named('Quentin')]).toEqual(['0', '0', '0'])
  } finally {
    for (const c of party.contexts) await c.close()
  }
})
