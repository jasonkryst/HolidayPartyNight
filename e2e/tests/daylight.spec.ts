import AxeBuilder from '@axe-core/playwright'
import { expect, test, type Page } from '@playwright/test'
import { address, joinPhone, playOnly, resizeTv, startParty, TV_SIZES } from './support'

// Daytime mode (#132): a light TV background whose text passes WCAG AA contrast.
// The evening look is held to the same check on every screen (#270).

/**
 * Freezes animations so axe measures the finished colours, not a fade-in. It also drops the body's
 * glow (a white-to-transparent gradient over the flat background): axe can't measure through a
 * gradient, and for dark text the flat colour under it is the worst case.
 */
async function still(page: Page) {
  await page.addStyleTag({ content: '*, *::before, *::after { animation: none !important; transition: none !important; } body { background-image: none !important; }' })
}

/** WCAG AA colour-contrast problems on the page, as "selector: why" lines. */
async function contrastProblems(page: Page): Promise<string[]> {
  await still(page)
  const result = await new AxeBuilder({ page }).withRules(['color-contrast']).analyze()
  return result.violations.flatMap((v) => v.nodes.map((n) => `${n.target.join(' ')} ${n.html.slice(0, 80)}: ${n.failureSummary?.split('\n').pop()?.trim()}`))
}

/**
 * Each test's TV gets its own client address: these tests reload the TV and start parties many times,
 * which would run into the per-address rate limits shared with the other specs.
 */
let nextAddress = 100
const ownAddress = async (tv: Page) => tv.context().setExtraHTTPHeaders({ 'X-Forwarded-For': address(nextAddress++) })
/** Contrast problems on the TV in both looks, flipping the page's look directly (the mode itself is tested above). */
async function bothLooks(tv: Page): Promise<string[]> {
  const problems: string[] = []
  for (const day of [true, false]) {
    await tv.evaluate((on) => { if (on) document.documentElement.dataset.daylight = 'on'; else delete document.documentElement.dataset.daylight }, day)
    problems.push(...(await contrastProblems(tv)).map((p) => `${day ? 'day' : 'evening'}: ${p}`))
  }
  await tv.evaluate(() => { document.documentElement.dataset.daylight = 'on' })
  return problems
}

const modeButton = (tv: Page) => tv.getByRole('button', { name: /Screen brightness/ })
/** A time on the TV's own clock (its time zone is America/Chicago, see startParty). */
const at = (hhmm: string) => new Date(`2026-12-30T${hhmm}:00-06:00`)

/** Steps the TV's button round to Auto, Day or Evening. */
async function setMode(tv: Page, mode: 'auto' | 'day' | 'night') {
  for (let i = 0; i < 3 && (await modeButton(tv).getAttribute('data-mode')) !== mode; i++) await modeButton(tv).click()
  await expect(modeButton(tv)).toHaveAttribute('data-mode', mode)
}

/** The average of the body's red, green and blue, 0 (black) to 255 (white). */
const brightness = (tv: Page) => tv.evaluate(() => {
  // Paint the computed colour (it may be color(srgb …) from color-mix) and read the pixel back.
  const g = document.createElement('canvas').getContext('2d')!
  g.fillStyle = getComputedStyle(document.body).backgroundColor
  g.fillRect(0, 0, 1, 1)
  const [r, gr, b] = g.getImageData(0, 0, 1, 1).data
  return (r + gr + b) / 3
})

async function reloadTv(tv: Page) {
  await tv.reload()
  await expect(tv.locator('.lobby__codevalue')).toHaveText(/^[A-Z]{4}$/)
}

test('Auto follows the screen\'s clock; Day and Evening override it and are remembered on that TV only', async ({ browser }) => {
  const party = await startParty(browser, async (tv) => { await ownAddress(tv); await tv.clock.setFixedTime(at('21:00')) })
  try {
    const { tv } = party
    const html = tv.locator('html')
    // Auto by default: evening at 9 pm.
    await expect(modeButton(tv)).toHaveAttribute('data-mode', 'auto')
    await expect(modeButton(tv)).toHaveAccessibleName(/Auto \(evening now\)/)
    await expect(html).not.toHaveAttribute('data-daylight', /.*/)
    expect(await brightness(tv)).toBeLessThan(80)

    // Auto at 10 am: light.
    await tv.clock.setFixedTime(at('10:00'))
    await reloadTv(tv)
    await expect(modeButton(tv)).toHaveAccessibleName(/Auto \(day now\)/)
    await expect(html).toHaveAttribute('data-daylight', 'on')
    expect(await brightness(tv)).toBeGreaterThan(200)

    // The edges: 06:59 is evening, 07:00 is day, 17:59 is day, 18:00 is evening.
    for (const [time, light] of [['06:59', false], ['07:00', true], ['17:59', true], ['18:00', false]] as const) {
      await tv.clock.setFixedTime(at(time))
      await reloadTv(tv)
      if (light) await expect(html, time).toHaveAttribute('data-daylight', 'on')
      else await expect(html, time).not.toHaveAttribute('data-daylight', /.*/)
    }

    // Evening overrides a daytime clock, and is remembered.
    await tv.clock.setFixedTime(at('12:00'))
    await reloadTv(tv)
    await setMode(tv, 'night')
    await expect(html).not.toHaveAttribute('data-daylight', /.*/)
    await reloadTv(tv)
    await expect(modeButton(tv)).toHaveAttribute('data-mode', 'night')
    await expect(html).not.toHaveAttribute('data-daylight', /.*/)

    // Day overrides an evening clock, and is remembered.
    await tv.clock.setFixedTime(at('22:00'))
    await setMode(tv, 'auto')
    await setMode(tv, 'day')
    await reloadTv(tv)
    await expect(modeButton(tv)).toHaveAttribute('data-mode', 'day')
    await expect(html).toHaveAttribute('data-daylight', 'on')

    // A phone in the same party (its own browser) is never changed.
    const phone = await joinPhone(browser, party, 'Hal')
    await expect(phone.locator('html')).not.toHaveAttribute('data-daylight', /.*/)

    // Back to Auto: the saved choice is cleared and the clock decides again (evening at 10 pm).
    await setMode(tv, 'auto')
    expect(await tv.evaluate(() => localStorage.getItem('np.tv.daylight'))).toBeNull()
    await expect(html).not.toHaveAttribute('data-daylight', /.*/)
    expect(party.errors).toEqual([])
  } finally {
    for (const c of party.contexts) await c.close()
  }
})

test('Auto turns the screen to evening by itself as 6 pm passes', async ({ browser }) => {
  const party = await startParty(browser, async (tv) => { await ownAddress(tv); await tv.clock.install({ time: at('17:59') }) })
  try {
    const html = party.tv.locator('html')
    await expect(html).toHaveAttribute('data-daylight', 'on')
    await party.tv.clock.runFor(61_000)
    await expect(html).not.toHaveAttribute('data-daylight', /.*/)
  } finally {
    for (const c of party.contexts) await c.close()
  }
})

test('a saved setting that isn\'t Day or Evening counts as Auto', async ({ browser }) => {
  const party = await startParty(browser, async (tv) => {
    await ownAddress(tv)
    await tv.clock.setFixedTime(at('10:00'))
    await tv.addInitScript(() => localStorage.setItem('np.tv.daylight', '<b>on</b>'))
  })
  try {
    await expect(modeButton(party.tv)).toHaveAttribute('data-mode', 'auto')
    await expect(party.tv.locator('html')).toHaveAttribute('data-daylight', 'on')
  } finally {
    for (const c of party.contexts) await c.close()
  }
})

test('the contrast check catches light text on the daytime background', async ({ browser }) => {
  // Negative control: proves the AA check below would fail if a colour were wrong.
  const party = await startParty(browser, ownAddress)
  try {
    await setMode(party.tv, 'day')
    await party.tv.addStyleTag({ content: '.lobby__title { color: #f4f0e6 !important; }' })
    expect((await contrastProblems(party.tv)).some((p) => p.includes('lobby__title'))).toBe(true)
  } finally {
    for (const c of party.contexts) await c.close()
  }
})

for (const edition of ['Christmas', 'Party Night']) {
  test(`${edition}: every game's TV screen passes AA contrast, by day and in the evening, and so do the phones`, async ({ browser }) => {
    test.setTimeout(300_000)
    const party = await startParty(browser, ownAddress)
    try {
      const { tv } = party
      await setMode(tv, 'day')
      const host = await joinPhone(browser, party, 'Hal')
      const others = [await joinPhone(browser, party, 'Bo'), await joinPhone(browser, party, 'Cy')]
      // Every game ends with each phone's record card (an /api request): give the phones their own addresses too.
      for (const phone of [host, ...others]) await ownAddress(phone)
      host.on('dialog', (d) => d.accept()) // "End the party now?"
      await host.getByRole('radio', { name: new RegExp(edition) }).click()
      if (edition === 'Party Night') await host.getByLabel(/Guest of honor/).selectOption({ label: 'Bo' })

      // The lobby, at every TV size.
      for (const size of TV_SIZES) {
        await resizeTv(tv, size)
        expect(await bothLooks(tv), `lobby ${size.width}×${size.height}`).toEqual([])
      }
      await resizeTv(tv, TV_SIZES[2])

      // Each edition's own list: Party Night's has every game, Christmas's its own fifteen.
      // Family Tree needs a Reunion's facts first (covered in reunion.spec); it uses the quiz screen.
      const games = (await host.locator('.picker__row strong').allInnerTexts()).filter((g) => g !== 'Family Tree')
      expect(games.length).toBeGreaterThan(10)

      for (const game of games) {
        await test.step(game, async () => {
          await playOnly(host, game)
          await host.getByRole('button', { name: /Start the party/ }).click()
          await expect(tv.locator('.intro')).toBeVisible()
          expect.soft(await bothLooks(tv), `${game} intro`).toEqual([])
          await host.getByRole('button', { name: 'Next', exact: true }).click()
          await expect(tv.locator('.tv__round')).toBeVisible()
          expect.soft(await bothLooks(tv), `${game} round`).toEqual([])
          // A player's phone (answer buttons and all); phones only have the one look.
          expect.soft(await contrastProblems(others[0]), `${game} round, Bo's phone`).toEqual([])
          await host.getByRole('contentinfo').getByRole('button', { name: 'End party' }).click()
          await expect(tv.locator('.podium, .awards, .results').first()).toBeVisible()
          expect.soft(await bothLooks(tv), `${game} end`).toEqual([])
          await host.getByRole('button', { name: 'Play again' }).click()
          await expect(host.locator('.phone--lobby')).toBeVisible()
        })
      }
      expect(party.errors).toEqual([])
    } finally {
      for (const c of party.contexts) await c.close()
    }
  })
}
