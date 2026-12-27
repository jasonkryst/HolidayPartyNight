import { expect, test } from '@playwright/test'
import { joinPhone, lookOf, SMALL_PHONE, startParty } from './support'

// Christmas's palette defaults (src/client/src/styles/tokens.css) and Party Night's override
// (Editions/Data/party-night.json). Switching must apply the override and clear it again.
const CHRISTMAS_PINE = '#0e3b2e'
const PARTY_PINE = '#1b1f4a'

test('a party: TV, three phones, a theme switch and the first game', async ({ browser }) => {
  const party = await startParty(browser)
  try {
    const host = await joinPhone(browser, party, 'Hal')
    const guest = await joinPhone(browser, party, 'Bo')
    const cy = await joinPhone(browser, party, 'Cy')

    // Everyone hangs on the TV's score rail.
    await expect(party.tv.locator('.ornament')).toHaveCount(3)
    await expect(party.tv.getByText('3 of 10')).toBeVisible()

    // The host switches theme; the TV and phones restyle from the edition files.
    // One phone's request for the new theme fails; it asks again by itself instead of waiting forever.
    await guest.route('**/api/editions/party-night', (r) => r.fulfill({ contentType: 'application/json', body: 'busy' }), { times: 1 })
    const themes = host.getByRole('radiogroup', { name: 'Theme' })
    await themes.getByRole('radio', { name: /Party Night/ }).click()
    await expect(party.tv.locator('html')).toHaveAttribute('data-edition', 'party-night')
    expect(await lookOf(party.tv)).toMatchObject({ backdrop: 'confetti', scoreRail: 'balloons', inlinePine: PARTY_PINE, pine: PARTY_PINE })
    await expect(party.tv.locator('.ornament__cap').first()).toBeHidden() // balloons, not baubles
    await expect(guest.locator('html')).toHaveAttribute('data-edition', 'party-night', { timeout: 10_000 })
    await expect(guest.getByRole('heading', { name: "You're in, Bo!" })).toBeVisible()

    // Party Night has occasions: every one ships with enough questions, and only the host picks.
    const occasions = host.getByRole('radiogroup', { name: 'Occasion' })
    const onTv = party.tv.locator('.lobby__occasion')
    await expect(occasions.getByRole('radio')).toHaveCount(5)
    await expect(occasions.getByRole('radio', { name: /Game Night/ })).toBeChecked()
    await expect(guest.getByRole('radiogroup', { name: 'Occasion' })).toHaveCount(0)
    await occasions.getByRole('radio', { name: /Birthday/ }).click()
    await expect(onTv).toContainText('Birthday')
    await occasions.getByRole('radio', { name: /Snow Day/ }).click()
    await expect(onTv).toContainText('Snow Day')
    await expect(host.getByText('always runs relaxed')).toBeVisible()

    // The picker fits the smallest phone.
    const phoneSize = host.viewportSize()!
    await host.setViewportSize(SMALL_PHONE.viewport)
    for (const o of await occasions.getByRole('radio').all()) {
      await expect(o).toBeEnabled()
      expect((await o.boundingBox())!.height).toBeGreaterThanOrEqual(43.5)
    }
    expect(await host.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(320)
    await host.setViewportSize(phoneSize)

    // The lobby fits the TV, including a 4K TV whose browser reports 1280 px.
    await party.tv.evaluate(() => (document.fullscreenElement ? document.exitFullscreen() : undefined))
    for (const size of [{ width: 1280, height: 610 }, { width: 3840, height: 2160 }, { width: 1920, height: 1080 }]) {
      await party.tv.setViewportSize(size)
      await expect(onTv).toBeInViewport({ ratio: 0.99 })
      await expect(party.tv.locator('.lobby__playlist')).toBeInViewport({ ratio: 0.99 })
    }

    await themes.getByRole('radio', { name: /Christmas/ }).click()
    await expect(occasions).toHaveCount(0) // Christmas has none
    await expect(onTv).toHaveCount(0)
    await expect(party.tv.locator('html')).toHaveAttribute('data-edition', 'christmas')
    expect(await lookOf(party.tv)).toMatchObject({ backdrop: 'snow', scoreRail: 'ornaments', inlinePine: '', pine: CHRISTMAS_PINE })
    await expect(party.tv.locator('.ornament__cap').first()).toBeVisible()
    await expect(party.tv.getByRole('heading', { name: /North Pole/ })).toBeVisible()

    // The guest of honor: a crown on the TV and on their own phone, and a wall to write on.
    await host.getByLabel(/Guest of honor/).selectOption({ label: 'Bo' })
    await expect(party.tv.locator('.ornament', { hasText: 'Bo' }).getByRole('img', { name: 'Guest of honor' })).toBeVisible()
    await expect(guest.getByRole('banner').getByRole('img', { name: 'Guest of honor' })).toBeVisible()
    await expect(guest.getByLabel(/Guest of honor/)).toHaveCount(1) // the crown only: just the host gets the picker
    await cy.getByRole('button', { name: /Holiday Notes/ }).click()
    await cy.getByRole('combobox', { name: 'To' }).selectOption({ label: "👑 Bo's Spotlight (on the TV)" })
    await cy.getByPlaceholder(/write your own/).fill('Best host ever')
    await cy.getByRole('button', { name: 'Send note' }).click()
    await expect(cy.getByText(/On Bo's Spotlight/)).toBeVisible()
    await cy.getByRole('button', { name: 'Close' }).click()

    // Start: the TV leaves the lobby for the first game's introduction.
    await host.getByRole('button', { name: /Start the party \(3 players\)/ }).click()
    await expect(party.tv.locator('.lobby__codevalue')).toHaveCount(0, { timeout: 20_000 })
    await expect(party.tv.locator('.intro__name, .tv__gamename').first()).toBeVisible({ timeout: 20_000 })

    expect(party.errors).toEqual([])
  } finally {
    for (const c of party.contexts) await c.close()
  }
})
