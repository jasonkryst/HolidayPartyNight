import { expect, test } from '@playwright/test'
import { joinPhone, lookOf, startParty } from './support'

// Christmas's palette defaults (src/client/src/styles/tokens.css) and Party Night's override
// (Editions/Data/party-night.json). Switching must apply the override and clear it again.
const CHRISTMAS_PINE = '#0e3b2e'
const PARTY_PINE = '#1b1f4a'

test('a party: TV, three phones, a theme switch and the first game', async ({ browser }) => {
  const party = await startParty(browser)
  try {
    const host = await joinPhone(browser, party, 'Hal')
    await joinPhone(browser, party, 'Bo')
    await joinPhone(browser, party, 'Cy')

    // Everyone hangs on the TV's score rail.
    await expect(party.tv.locator('.ornament')).toHaveCount(3)
    await expect(party.tv.getByText('3 of 10')).toBeVisible()

    // The host switches theme; the TV and phones restyle from the edition files.
    const themes = host.getByRole('radiogroup', { name: 'Theme' })
    await themes.getByRole('radio', { name: /Party Night/ }).click()
    await expect(party.tv.locator('html')).toHaveAttribute('data-edition', 'party-night')
    expect(await lookOf(party.tv)).toMatchObject({ backdrop: 'confetti', scoreRail: 'balloons', inlinePine: PARTY_PINE, pine: PARTY_PINE })
    await expect(party.tv.locator('.ornament__cap').first()).toBeHidden() // balloons, not baubles

    await themes.getByRole('radio', { name: /Christmas/ }).click()
    await expect(party.tv.locator('html')).toHaveAttribute('data-edition', 'christmas')
    expect(await lookOf(party.tv)).toMatchObject({ backdrop: 'snow', scoreRail: 'ornaments', inlinePine: '', pine: CHRISTMAS_PINE })
    await expect(party.tv.locator('.ornament__cap').first()).toBeVisible()
    await expect(party.tv.getByRole('heading', { name: /North Pole/ })).toBeVisible()

    // Start: the TV leaves the lobby for the first game's introduction.
    await host.getByRole('button', { name: /Start the party \(3 players\)/ }).click()
    await expect(party.tv.locator('.lobby__codevalue')).toHaveCount(0, { timeout: 20_000 })
    await expect(party.tv.locator('.intro__name, .tv__gamename').first()).toBeVisible({ timeout: 20_000 })

    expect(party.errors).toEqual([])
  } finally {
    for (const c of party.contexts) await c.close()
  }
})
