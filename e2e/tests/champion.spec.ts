import { execFileSync } from 'node:child_process'
import { randomUUID } from 'node:crypto'
import AxeBuilder from '@axe-core/playwright'
import { expect, test, type Browser, type Page } from '@playwright/test'
import { resizeTv, SMALL_PHONE, startParty, TV_SIZES, watchErrors, type Party } from './support'

// #240: last time's winner, back with the same family, defends the title.

const DB = process.env.E2E_DB
const sql = (q: string) => execFileSync('docker', ['exec', DB!, 'psql', '-U', 'northpole', '-d', 'northpole', '-v', 'ON_ERROR_STOP=1', '-At', '-c', q], { encoding: 'utf8', stdio: 'pipe' }).trim()

/** A finished party of this edition last Christmas, ranked by the order given (first one won). */
function lastYear(edition: string, ranked: { profile: string; name: string }[]) {
  const game = randomUUID()
  const at = '2025-12-25T22:00:00Z'
  sql(`INSERT INTO games ("Id","RoomCode","Status","Playlist","Pace","Edition","StartedAt","EndedAt") VALUES ('${game}','PAST','finished','{reindeer-quiz}','normal','${edition}','${at}','${at}');
    ${ranked.map((p, i) => `INSERT INTO game_players ("GameId","PlayerId","Name","Avatar","Score","ProfileId","Rank","JoinedAt") VALUES ('${game}','${randomUUID()}','${p.name}','reindeer',${1000 - i * 100},'${p.profile}',${i + 1},'${at}');`).join('\n')}`)
}

/** A phone with its own saved profile id joins (like a phone that played here before). */
async function join(browser: Browser, party: Party, name: string, profile: string): Promise<Page> {
  const ctx = await browser.newContext(SMALL_PHONE)
  party.contexts.push(ctx)
  const phone = await ctx.newPage()
  watchErrors(phone, party.errors)
  await phone.addInitScript((id) => localStorage.setItem('np.profileId', id), profile)
  await phone.goto(`/join/${party.code}`)
  await phone.locator('#name').fill(name)
  await phone.getByRole('button', { name: 'Join the party' }).click()
  await expect(phone.getByRole('banner')).toContainText(name)
  return phone
}

test('the defending champion: shown only when they and their family are back', async ({ browser, request }) => {
  test.skip(!DB, 'needs the containers from scripts/e2e.sh')
  test.setTimeout(120_000)
  const edition = (await (await request.get('/api/config')).json()).edition.id as string
  const [ann, bo, cy] = [randomUUID(), randomUUID(), randomUUID()]
  lastYear(edition, [{ profile: bo, name: 'Bo' }, { profile: ann, name: 'Ann' }, { profile: cy, name: 'Cy' }])

  const party = await startParty(browser)
  try {
    const { tv } = party
    const banner = tv.locator('.lobby__champion')
    const trophies = tv.getByRole('img', { name: 'Defending champion' })

    // Only Ann so far: one phone from last year is not "the same family", and the winner isn't here.
    const host = await join(browser, party, 'Ann', ann)
    host.on('dialog', (d) => d.accept())
    // A newcomer makes two phones, but only one of them was there last year.
    await join(browser, party, 'Di', randomUUID())
    await expect(tv.locator('.ornament')).toHaveCount(2)
    await expect(banner).toHaveCount(0)
    await expect(trophies).toHaveCount(0)

    // Bo, last year's winner, arrives: the title is on the line.
    const champ = await join(browser, party, 'Bo', bo)
    await expect(banner).toContainText('Bo is back to defend the')
    await expect(banner).toContainText('2025 title')
    await expect(trophies).toHaveCount(1)
    await expect(tv.locator('.ornament', { has: trophies })).toContainText('Bo')
    await expect(champ.locator('.champion-card')).toContainText("You're the defending champion")
    await expect(host.locator('.champion-card')).toHaveCount(0)
    // Fits the smallest phone.
    expect(await champ.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(320)

    // Readable in both looks (WCAG AA), whatever the test machine's clock says.
    // A flat background (the gradient's worst case), or axe can't measure and skips the check.
    await tv.addStyleTag({ content: 'body { background-image: none !important; }' })
    for (const day of [false, true]) {
      await tv.evaluate((on) => { if (on) document.documentElement.dataset.daylight = 'on'; else delete document.documentElement.dataset.daylight }, day)
      const axe = await new AxeBuilder({ page: tv }).include('.lobby__champion').include('.ornament').withRules(['color-contrast']).analyze()
      expect(axe.violations.flatMap((v) => v.nodes.map((n) => n.html)), day ? 'daytime' : 'evening').toEqual([])
    }

    // The banner and ornaments stay on screen at every TV size.
    for (const size of TV_SIZES) {
      await resizeTv(tv, size)
      const box = await banner.boundingBox()
      expect(box, `${size.width}×${size.height}`).not.toBeNull()
      expect(box!.y + box!.height, `${size.width}×${size.height}`).toBeLessThanOrEqual(size.height)
      expect(box!.x + box!.width, `${size.width}×${size.height}`).toBeLessThanOrEqual(size.width)
    }

    // The first game's intro says so too, and the trophy stays on the ornament all party.
    await host.getByRole('button', { name: /Start the party/ }).click()
    await expect(tv.locator('.intro__champion')).toContainText('Bo defends the')
    await expect(trophies).toHaveCount(1)
    expect(party.errors).toEqual([])
  } finally {
    for (const c of party.contexts) await c.close()
  }
})
