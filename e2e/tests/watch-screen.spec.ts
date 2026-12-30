import { expect, test, type Browser, type Page } from '@playwright/test'
import { joinPhone, playOnly, SMALL_PHONE, startParty, TV, watchErrors, type Party } from './support'

/** The TV's "Add a screen" link for this party. */
async function watchLink(party: Party): Promise<string> {
  await party.tv.getByRole('button', { name: 'Add a screen' }).click()
  const dialog = party.tv.getByRole('dialog', { name: 'Add another screen' })
  await expect(dialog).toBeVisible()
  const url = (await dialog.locator('.addscreen__url').innerText()).trim()
  await dialog.getByRole('button', { name: 'Done' }).click()
  await expect(dialog).toBeHidden()
  return url
}

async function openScreen(browser: Browser, party: Party, url: string): Promise<Page> {
  const ctx = await browser.newContext(TV)
  party.contexts.push(ctx)
  const page = await ctx.newPage()
  watchErrors(page, party.errors)
  await page.goto(url)
  return page
}

test('a second screen mirrors the party but cannot control it', async ({ browser }) => {
  test.setTimeout(120_000)
  const party = await startParty(browser)
  try {
    const url = await watchLink(party)
    // The secret rides in the fragment, which browsers never send to the server.
    const link = new URL(url)
    expect(link.pathname).toBe(`/watch/${party.code}`)
    expect(link.hash).toMatch(/^#[0-9a-f]{32}$/)

    const screen = await openScreen(browser, party, url)
    await expect(screen.locator('.lobby__codevalue')).toHaveText(party.code)
    await expect(screen.getByText('Watch-only screen')).toBeVisible()
    expect(new URL(screen.url()).hash).toBe('') // wiped from the address bar once read
    // No party controls on a watch screen.
    await expect(screen.getByRole('button', { name: 'New party' })).toHaveCount(0)
    await expect(screen.getByRole('button', { name: 'Add a screen' })).toHaveCount(0)

    // It follows the party live.
    const host = await joinPhone(browser, party, 'Hal', SMALL_PHONE)
    await joinPhone(browser, party, 'Bo', SMALL_PHONE)
    await expect(screen.locator('.garland .ornament')).toHaveCount(2)

    // A refresh keeps watching (the token is kept for the tab).
    await screen.reload()
    await expect(screen.locator('.garland .ornament')).toHaveCount(2)

    await playOnly(host, 'Reindeer Quiz')
    await host.getByRole('button', { name: /Start the party/ }).click()
    await expect(screen.locator('.tv--roundintro')).toBeVisible()

    // Enter on the watch screen does nothing; on the TV it starts the game.
    await screen.keyboard.press('Enter')
    await screen.waitForTimeout(1_500)
    await expect(party.tv.locator('.tv--roundintro')).toBeVisible()
    await party.tv.keyboard.press('Enter')
    await expect(screen.locator('.tv--playing')).toBeVisible()

    // The TV's own "Add a screen" panel closes on Enter instead of advancing the party.
    await party.tv.getByRole('button', { name: 'Add a screen' }).click()
    await party.tv.keyboard.press('Enter')
    await expect(party.tv.getByRole('dialog')).toBeHidden()
    await expect(party.tv.locator('.tv--playing')).toBeVisible()

    expect(party.errors).toEqual([])
  } finally {
    for (const c of party.contexts) await c.close()
  }
})

test('watch links: a wrong token, a missing token and a fourth extra screen are turned away', async ({ browser }) => {
  test.setTimeout(120_000)
  const party = await startParty(browser)
  try {
    const url = await watchLink(party)

    const wrong = await openScreen(browser, party, url.replace(/#.*/, `#${'0'.repeat(32)}`))
    await expect(wrong.getByRole('alert')).toContainText(/ended|out of date/)

    const missing = await openScreen(browser, party, url.replace(/#.*/, ''))
    await expect(missing.getByRole('alert')).toContainText('Add a screen')

    // Up to three extra screens; the fourth is refused while they're all watching.
    const screens = []
    for (let i = 0; i < 3; i++) {
      const s = await openScreen(browser, party, url)
      await expect(s.locator('.lobby__codevalue')).toHaveText(party.code)
      screens.push(s)
    }
    const fourth = await openScreen(browser, party, url)
    await expect(fourth.getByRole('alert')).toContainText('3 extra screens')

    // When one closes, its seat frees up (as soon as the server sees the connection drop).
    await screens[0].context().close()
    await expect(async () => {
      const again = await openScreen(browser, party, url)
      await expect(again.locator('.lobby__codevalue')).toHaveText(party.code, { timeout: 3_000 })
    }).toPass({ timeout: 20_000 })

    expect(party.errors).toEqual([])
  } finally {
    for (const c of party.contexts) await c.close().catch(() => {})
  }
})
