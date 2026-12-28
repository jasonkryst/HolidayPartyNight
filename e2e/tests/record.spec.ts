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
