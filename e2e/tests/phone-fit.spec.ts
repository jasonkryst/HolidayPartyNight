import { expect, test, type Page } from '@playwright/test'
import { joinPhone, SMALL_PHONE, startParty } from './support'

/** Controls in the main area whose bottom edge is under the dock (or off screen) before any scrolling. */
function coveredControls(page: Page) {
  return page.evaluate(() => {
    window.scrollTo(0, 0)
    const dockTop = document.querySelector('.phone__dock')!.getBoundingClientRect().top
    return [...document.querySelectorAll('.phone__main :is(button, input, textarea, select)')]
      .filter((e) => e.getBoundingClientRect().height > 0 && e.getBoundingClientRect().bottom > dockTop + 1)
      .map((e) => (e.textContent || e.getAttribute('aria-label') || e.tagName).trim())
  })
}

/** Leaves only this game ticked in the host's lobby. */
async function playOnly(host: Page, name: string) {
  const box = (n: string | RegExp) => host.locator('.picker__row', { has: host.getByText(n, { exact: true }) }).getByRole('checkbox')
  if (!(await box(name).isChecked())) await box(name).click()
  await expect(box(name)).toBeChecked()
  const others = host.locator('.picker__row--on', { hasNot: host.getByText(name, { exact: true }) })
  for (let left = await others.count(); left > 0; left--) {
    await others.first().getByRole('checkbox').click()
    await expect(others).toHaveCount(left - 1)
  }
}

// Each game's tallest screen: after answering, when the answer can still be changed.
const GAMES: { game: string; act: (p: Page) => Promise<void>; then: RegExp }[] = [
  { game: 'Hot Take', act: (p) => p.getByRole('button', { name: 'Lock it in' }).click(), then: /Change my take/ },
  { game: 'Guesstimate', act: async (p) => { await p.getByLabel('Your guess').fill('42'); await p.getByRole('button', { name: 'Lock in guess' }).click() }, then: /Change guess/ },
  { game: 'Line It Up', act: (p) => p.locator('.sort-choices .key').first().click(), then: /./ },
  { game: 'Countdown Freeze', act: (p) => p.getByRole('button', { name: 'START' }).click(), then: /STOP/ },
  { game: 'Know the Guest', act: async (p) => { await p.getByLabel(/Your (answer|guess)/).fill('Pizza'); await p.getByRole('button', { name: 'Lock it in' }).click() }, then: /Change it/ },
  { game: 'Doodle Telephone', act: async () => {}, then: /Pass it on/ },
]

// One party for every game: each extra party costs lookups, and the app's rate limits are real.
test('320×568: no game hides its controls behind the bottom bar', async ({ browser }) => {
  test.setTimeout(180_000)
  const party = await startParty(browser)
  try {
    const host = await joinPhone(browser, party, 'Hal', SMALL_PHONE)
    const guest = await joinPhone(browser, party, 'Bo', SMALL_PHONE)
    await joinPhone(browser, party, 'Cy', SMALL_PHONE) // never answers, so the round stays open
    host.on('dialog', (d) => d.accept()) // "End the party now?"
    await host.getByRole('radio', { name: /Party Night/ }).click()
    await expect(host.locator('html')).toHaveAttribute('data-edition', 'party-night')
    // Know the Guest is only on the list while someone wears the crown.
    const guestGame = host.locator('.picker__row', { hasText: 'Know the Guest' })
    await expect(guestGame).toHaveCount(0)
    await host.getByLabel(/Guest of honor/).selectOption({ label: 'Bo' })
    await expect(guestGame).toHaveCount(1)

    for (const { game, act, then } of GAMES) {
      await test.step(game, async () => {
        await playOnly(host, game)
        await host.getByRole('button', { name: /Start the party/ }).click()
        await host.getByRole('button', { name: 'Next', exact: true }).click()

        for (const phone of [host, guest]) {
          await expect(phone.locator('.phone--playing :is(.phone-prompt, .tele-word)')).toBeVisible()
          expect(await coveredControls(phone)).toEqual([])
          await act(phone)
          await expect(phone.getByRole('main').getByRole('button', { name: then }).first()).toBeVisible()
          expect(await coveredControls(phone)).toEqual([])
          // Nothing makes the page wider than the phone.
          expect(await phone.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(320)
        }

        // The host's controls are all there, big enough to tap, and still named for screen readers.
        const dock = host.getByRole('contentinfo')
        for (const name of [/End party/, /Skip ahead/, /Shout-outs/]) {
          const size = await dock.getByRole('button', { name }).boundingBox()
          expect(size!.height).toBeGreaterThanOrEqual(43.5)
          expect(size!.x + size!.width).toBeLessThanOrEqual(320)
        }
        await expect(dock).toContainText('Party Captain')

        await dock.getByRole('button', { name: 'End party' }).click()
        await host.getByRole('button', { name: 'Play again' }).click()
        await expect(host.locator('.phone--lobby')).toBeVisible()
      })
    }
    // Several phones on one IP can use up the shared lookup limit (issue #89): not what this test is about.
    expect(party.errors.filter((e) => !e.includes('status of 429'))).toEqual([])
  } finally {
    for (const c of party.contexts) await c.close()
  }
})

test('taller phones keep the two-row host bar', async ({ browser }) => {
  const party = await startParty(browser)
  try {
    const host = await joinPhone(browser, party, 'Hal')
    await joinPhone(browser, party, 'Bo')
    await host.getByRole('button', { name: /Start the party/ }).click()
    const badge = host.locator('.phone__elfbadge')
    await expect(badge).toBeVisible()
    expect((await badge.boundingBox())!.width).toBeGreaterThan(40)
  } finally {
    for (const c of party.contexts) await c.close()
  }
})
