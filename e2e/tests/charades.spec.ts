import { expect, test, type Page } from '@playwright/test'
import { joinPhone, playOnly, resizeTv, startParty, TV_SIZES } from './support'

test('Charades Relay: a right guess scores for both, and the TV never shows a prompt', async ({ browser }) => {
  const party = await startParty(browser)
  try {
    const phones: Record<string, Page> = {}
    for (const name of ['Hal', 'Bo', 'Cy']) phones[name] = await joinPhone(browser, party, name)
    const host = phones.Hal
    await host.getByRole('radio', { name: /Party Night/ }).click()
    await expect(host.locator('html')).toHaveAttribute('data-edition', 'party-night')
    await playOnly(host, 'Charades Relay')

    // Everything the server sends the TV, not just what it draws.
    const frames: string[] = []
    party.tv.on('websocket', (ws) => ws.on('framereceived', (f) => frames.push(String(f.payload))))
    await party.tv.reload()
    await expect(party.tv.locator('.lobby__codevalue')).toHaveText(party.code)

    await host.getByRole('button', { name: /Start the party/ }).click()
    await host.getByRole('button', { name: 'Next', exact: true }).click()

    const who = party.tv.locator('.charades__who strong')
    await expect(party.tv.locator('.charades__who')).toContainText('is acting')
    const actor = phones[await who.innerText()]
    const [winner, other] = Object.values(phones).filter((p) => p !== actor)
    const prompt = actor.locator('.charades-prompt')
    const first = await prompt.innerText()

    await winner.getByLabel('Your guess').fill('Definitely wrong')
    await winner.getByRole('button', { name: 'Guess', exact: true }).click()
    await expect(winner.getByRole('status')).toContainText('guess again')
    await expect(other.getByRole('main')).not.toContainText(first)

    await winner.getByLabel('Your guess').fill(first)
    await expect(async () => { // guesses are spaced out, so the first try can be too soon
      if (await winner.getByLabel('Your guess').inputValue() === '') await winner.getByLabel('Your guess').fill(first)
      await winner.getByRole('button', { name: 'Guess', exact: true }).click()
      await expect(winner.getByRole('status')).toContainText('You got it', { timeout: 1500 })
    }).toPass()
    await expect(prompt).not.toHaveText(first)
    await expect(actor.getByRole('main')).toContainText('solved so far: 1')
    await expect(party.tv.locator('.charades__counts')).toContainText('1 solved')

    // Pass moves on without scoring.
    const second = await prompt.innerText()
    await actor.getByRole('button', { name: /Pass/ }).click()
    await expect(prompt).not.toHaveText(second)
    await expect(actor.getByRole('main')).toContainText('solved so far: 1')

    for (const size of TV_SIZES) {
      await resizeTv(party.tv, size)
      await expect(party.tv.locator('.charades__counts')).toBeInViewport({ ratio: 0.99 })
    }

    // Skip to the recap: the phones list the answers, the TV still doesn't have them.
    await host.getByRole('button', { name: /Skip ahead/ }).click()
    await expect(other.locator('.charades-recap')).toContainText(first)
    await expect(party.tv.getByText('The answers are on your phones.')).toBeVisible()
    expect(frames.length).toBeGreaterThan(0)
    for (const text of [first, second, 'Definitely wrong']) expect(frames.some((f) => f.includes(text))).toBe(false)
    expect(party.errors).toEqual([])
  } finally {
    for (const c of party.contexts) await c.close()
  }
})
