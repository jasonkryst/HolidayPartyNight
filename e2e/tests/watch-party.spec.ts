import { expect, test, type Page } from '@playwright/test'
import { coveredControls, joinPhone, playOnly, SMALL_PHONE, resizeTv, startParty, TV_SIZES } from './support'

const timer = (p: Page) => p.getByRole('timer')
const seconds = async (p: Page) => Number((await timer(p).getAttribute('aria-label'))!.match(/\d+/)![0])

test('Watch Party: pause mid-game, predict at halftime, score at the final whistle', async ({ browser }) => {
  test.setTimeout(120_000)
  const party = await startParty(browser)
  try {
    const host = await joinPhone(browser, party, 'Hal', SMALL_PHONE)
    const bo = await joinPhone(browser, party, 'Bo', SMALL_PHONE)
    host.on('dialog', (d) => d.accept())
    await host.getByRole('radio', { name: /Party Night/ }).click()
    await host.getByRole('radio', { name: /Watch Party/ }).click()
    await playOnly(host, 'Hot Take')
    await host.getByRole('button', { name: /Start the party/ }).click()
    await host.getByRole('button', { name: 'Next', exact: true }).click()

    // Bo has moved a slider but not sent it when the match kicks off.
    const slider = bo.getByRole('slider').first()
    await slider.fill('9')
    await expect(bo.getByRole('button', { name: /Pause/ })).toHaveCount(0) // the host's button only
    const pause = host.getByRole('button', { name: 'Pause the party' })
    const box = (await pause.boundingBox())!
    expect(box.height).toBeGreaterThanOrEqual(43.5)
    const before = await seconds(party.tv)
    await pause.click()
    for (const page of [party.tv, host, bo]) await expect(page.getByRole('heading', { name: 'The big game is on!' })).toBeVisible()
    await expect(slider).toBeHidden()
    await party.tv.keyboard.press('Enter') // the TV's Next key does nothing

    // Halftime: the host names the teams, everyone predicts.
    await host.getByLabel('First team').fill('Reds')
    await host.getByLabel('Second team').fill('Blues')
    await host.getByRole('button', { name: 'Start predictions' }).click()
    await expect(party.tv.getByText('Halftime predictions:')).toBeVisible()
    await bo.getByLabel('My prediction: Reds').fill('24')
    await bo.getByLabel('My prediction: Blues').fill('17')
    expect(await coveredControls(bo)).toEqual([])
    await bo.getByRole('button', { name: 'Lock it in' }).click()
    await expect(bo.getByRole('status')).toContainText('You said 24–17')
    await expect(party.tv.locator('.paused')).toContainText('1 in so far')
    await expect(party.tv.locator('.paused')).not.toContainText('24')
    for (const page of [host, bo]) expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(320)

    await host.getByRole('button', { name: /Close predictions/ }).click()
    await expect(party.tv.locator('.picks__list')).toContainText('24–17')
    for (const size of TV_SIZES) {
      await resizeTv(party.tv, size)
      await expect(party.tv.locator('.picks__list')).toBeInViewport({ ratio: 0.99 })
      await expect(party.tv.locator('.paused__icon')).toBeInViewport({ ratio: 0.99 })
    }

    // Back to the party: the same time left, and Bo's slider where they left it.
    await host.getByRole('button', { name: /Resume/ }).click()
    await expect(timer(party.tv)).toBeVisible()
    const after = await seconds(party.tv)
    expect(after).toBeLessThanOrEqual(before)
    expect(after).toBeGreaterThanOrEqual(before - 4)
    await expect(slider).toHaveValue('9')

    // The party ends before the match does: the podium waits.
    await host.getByRole('button', { name: 'End party' }).click()
    await expect(party.tv.getByText(/waiting for the final whistle/)).toBeVisible()
    for (const size of TV_SIZES) {
      await resizeTv(party.tv, size)
      await expect(party.tv.locator('.picks')).toBeInViewport({ ratio: 0.99 })
    }
    await host.getByLabel('Final score: Reds').fill('24')
    await host.getByLabel('Final score: Blues').fill('17')
    await host.getByRole('button', { name: "That's the final score" }).click()
    await expect(bo.getByRole('main')).toContainText('+700')
    await expect(party.tv.locator('.picks__pts')).toHaveText('+700')
    await expect(party.tv.locator('.podium')).toContainText('Bo', { timeout: 25_000 })
    expect(party.errors).toEqual([])
  } finally {
    for (const c of party.contexts) await c.close()
  }
})
