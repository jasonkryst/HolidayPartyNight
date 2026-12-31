import { execFileSync } from 'node:child_process'
import { expect, test, type Page } from '@playwright/test'
import { joinPhone, playOnly, resizeTv, SMALL_PHONE, startParty, TV_SIZES, type Party } from './support'

// #247: the no-losers way to play. No scores or ranks anywhere, an award for everyone, and no place in the records.

const DB = process.env.E2E_DB
const sql = (q: string) => execFileSync('docker', ['exec', DB!, 'psql', '-U', 'northpole', '-d', 'northpole', '-v', 'ON_ERROR_STOP=1', '-At', '-c', q], { encoding: 'utf8', stdio: 'pipe' }).trim()

/** The host picks "Everyone gets an award", one quick game, and starts. */
async function startEveryoneParty(host: Page) {
  host.on('dialog', (d) => d.accept()) // "End the party now?"
  await host.getByRole('radio', { name: /Everyone gets an award/ }).click()
  await expect(host.getByText('Last game scores double points')).toHaveCount(0)
  await expect(host.getByText(/mystery gifts, side bets/)).toHaveCount(0)
  await playOnly(host, 'Reindeer Quiz')
  await host.getByRole('button', { name: /Start the party/ }).click()
  await host.getByRole('button', { name: 'Next', exact: true }).click() // past the intro
}

/** Awards that stick out of the TV's window. */
const offScreenAwards = (tv: Page) => tv.evaluate(() =>
  [...document.querySelectorAll('.awards .award')].map((e) => e.getBoundingClientRect())
    .filter((b) => b.left < 0 || b.top < 0 || b.right > window.innerWidth + 0.5 || b.bottom > window.innerHeight + 0.5).length)

test('no scores anywhere, an award for everyone, and no place in the Hall of Fame', async ({ browser, request }) => {
  test.skip(!DB, 'needs the containers from scripts/e2e.sh')
  test.setTimeout(150_000)
  const party: Party = await startParty(browser)
  try {
    const { tv } = party
    const tag = Date.now().toString(36).slice(-4)
    const names = [`Hal${tag}`, `Bo${tag}`, `Cy${tag}`]
    const [host, bo, cy] = [await joinPhone(browser, party, names[0], SMALL_PHONE), await joinPhone(browser, party, names[1], SMALL_PHONE), await joinPhone(browser, party, names[2], SMALL_PHONE)]
    await startEveryoneParty(host)
    await expect(tv.locator('.tv--playing')).toBeVisible()

    // Mid-game: no totals on the garland, and no points or place on any phone's top bar.
    await expect(tv.locator('.ornament__score')).toHaveCount(0)
    for (const phone of [host, bo, cy]) await expect(phone.locator('.phone__me')).not.toContainText('pts')

    // Answer the questions until the round's over: the results list everyone with no places or points.
    await expect(async () => {
      if (await tv.locator('.results').isVisible()) return
      for (const phone of [host, bo, cy]) { // the host plays too: once everyone's answered, the next question comes
        const pick = phone.locator('.answer-grid .key').first()
        if (await pick.isVisible()) await pick.click({ timeout: 500 }).catch(() => {})
      }
      if (await host.getByRole('button', { name: 'Next', exact: true }).isVisible()) await host.getByRole('button', { name: 'Next', exact: true }).click({ timeout: 500 }).catch(() => {})
      await expect(tv.locator('.results')).toBeVisible({ timeout: 1000 })
    }).toPass({ timeout: 90_000 })
    await expect(tv.locator('.board--plain .board__row')).toHaveCount(3)
    await expect(tv.locator('.board__score, .board__place, .board__delta, .board__bar')).toHaveCount(0)
    await expect(bo.locator('.bignum')).not.toContainText('#')
    await expect(bo.getByText(/points/)).toHaveCount(0)

    // The end: an award for each of them, different ones, and no podium.
    await host.getByRole('contentinfo').getByRole('button', { name: 'End party' }).click()
    const awards = tv.locator('.awards--everyone .award')
    await expect(awards).toHaveCount(3)
    expect(new Set(await tv.locator('.award__title').allInnerTexts()).size).toBe(3)
    await expect(tv.locator('.podium__steps')).toHaveCount(0)
    for (const size of TV_SIZES) {
      await resizeTv(tv, size)
      await expect.poll(() => offScreenAwards(tv), { message: `${size.width}×${size.height}` }).toBe(0)
    }
    for (const phone of [host, bo, cy]) {
      await expect(phone.getByRole('heading', { name: /You earned an award/ })).toBeVisible()
      await expect(phone.locator('.award--phone')).toHaveCount(1)
      await expect(phone.locator('.bignum')).toHaveCount(0)
      await expect(phone.getByText(/Best score|pts a game/)).toHaveCount(0) // no record card with points at the end
      expect(await phone.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(320)
    }

    // Saved without places, and kept out of the Hall of Fame (recent games, top scores and wins).
    await expect.poll(() => sql(`SELECT g."Ending" || '|' || count(p."Rank") FROM games g JOIN game_players p ON p."GameId" = g."Id" WHERE p."Name" = '${names[1]}' AND g."Status" = 'finished' GROUP BY g."Ending"`), { timeout: 15_000 }).toBe('everyone|0')
    const hall = await (await request.get('/api/hall-of-fame')).text()
    for (const n of names) expect(hall).not.toContain(n)

    // Each player's own record (from the home page) has the party, marked as everyone's, with no place.
    await bo.goto('/')
    await bo.getByRole('button', { name: /See my record/ }).click()
    await expect(bo.getByRole('dialog').locator('.recordpage__place')).toHaveText('🎉')
    expect(party.errors).toEqual([])
  } finally {
    for (const c of party.contexts) await c.close()
  }
})

test('sixteen awards fit on every TV size', async ({ browser }) => {
  test.setTimeout(240_000)
  const party = await startParty(browser)
  try {
    const phones: Page[] = []
    for (let i = 1; i <= 16; i++) phones.push(await joinPhone(browser, party, `Elf ${i}`, SMALL_PHONE)) // Room.MaxPlayers
    await startEveryoneParty(phones[0])
    await expect(party.tv.locator('.tv--playing')).toBeVisible()
    await phones[0].getByRole('contentinfo').getByRole('button', { name: 'End party' }).click()
    await expect(party.tv.locator('.awards--everyone .award')).toHaveCount(16)
    expect(new Set(await party.tv.locator('.award__title').allInnerTexts()).size).toBe(16)
    for (const size of TV_SIZES) {
      await resizeTv(party.tv, size)
      await expect.poll(() => offScreenAwards(party.tv), { message: `${size.width}×${size.height}` }).toBe(0)
    }
    expect(party.errors).toEqual([])
  } finally {
    for (const c of party.contexts) await c.close()
  }
})
