import { expect, test, type Page } from '@playwright/test'
import { coveredControls, joinPhone, playOnly, SMALL_PHONE, resizeTv, startParty, TV_SIZES } from './support'

const FACTS = [1, 2, 3].map((n) => ({ question: `Family question ${n}?`, right: `Truth ${n}`, wrong: [`Fib ${n}a`, `Fib ${n}b`] }))

async function chooseReunion(host: Page) {
  await host.getByRole('radio', { name: /Party Night/ }).click()
  await host.getByRole('radio', { name: /Reunion/ }).click()
}

async function addFact(host: Page, f: (typeof FACTS)[number]) {
  await host.getByLabel('Question', { exact: true }).fill(f.question)
  await host.getByLabel('Right answer').fill(f.right)
  await host.getByLabel('Wrong answer', { exact: true }).fill(f.wrong[0])
  await host.getByLabel('Another wrong answer').fill(f.wrong[1])
  await host.getByRole('button', { name: 'Add this fact' }).click()
}

test('Reunion: family facts stay on the author\'s phone, then make a quiz', async ({ browser }) => {
  const party = await startParty(browser)
  const frames: string[] = []
  try {
    const host = await joinPhone(browser, party, 'Hal', SMALL_PHONE)
    const bo = await joinPhone(browser, party, 'Bo', SMALL_PHONE)
    for (const page of [party.tv, bo]) {
      page.on('websocket', (ws) => ws.on('framereceived', (f) => frames.push(String(f.payload))))
      await page.reload()
    }
    await expect(bo.getByRole('heading', { name: "You're in, Bo!" })).toBeVisible()

    await chooseReunion(host)
    const quiz = host.locator('.picker__row', { hasText: 'Family Tree' })
    await expect(quiz).toHaveCount(0)

    // A fact with the same answer twice is refused, and nothing typed is lost.
    await addFact(host, { ...FACTS[0], wrong: [FACTS[0].right, 'Fib'] })
    await expect(host.getByRole('alert')).toContainText('same answer twice')
    await expect(host.getByLabel('Right answer')).toHaveValue(FACTS[0].right)

    for (const [i, f] of FACTS.entries()) {
      await addFact(host, f)
      await expect(host.locator('.facts__list li')).toHaveCount(i + 1)
    }
    await expect(quiz).toHaveCount(1)
    expect(await host.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(320)
    expect(frames.length).toBeGreaterThan(0)
    expect(frames.filter((f) => /Family question \d|Truth \d|Fib \d/.test(f))).toEqual([]) // not to the TV, not to Bo

    await playOnly(host, 'Family Tree')
    await host.getByRole('button', { name: /Start the party/ }).click()
    await host.getByRole('button', { name: 'Next', exact: true }).click()
    await expect(host.getByRole('heading', { name: "You're the quizmaster" })).toBeVisible()
    await expect(bo.locator('.phone-prompt')).toContainText('Family question')
    expect(await coveredControls(bo)).toEqual([])
    await expect(party.tv.getByText('Quizmaster:')).toBeVisible()
    for (const size of TV_SIZES) {
      await resizeTv(party.tv, size)
      for (const c of await party.tv.locator('.choice').all()) await expect(c).toBeInViewport({ ratio: 0.99 })
    }

    await bo.getByRole('button', { name: /Truth/ }).click()
    await expect(bo.getByText('You know your family!')).toBeVisible()
    await expect(host.getByText('They know their stuff!')).toBeVisible()
    await expect(party.tv.locator('.choice--right')).toContainText('Truth')
    expect(party.errors).toEqual([])

    // The author's phone offers the same facts at the next Reunion.
    const next = await startParty(browser)
    party.contexts.push(...next.contexts)
    await host.goto(`/join/${next.code}`)
    await host.locator('#name').fill('Hal')
    await expect(host.locator('.avatar-pick input:not(:disabled)').first()).toBeVisible()
    await host.getByRole('button', { name: 'Join the party' }).click()
    await chooseReunion(host)
    await host.getByRole('button', { name: 'Use my 3 saved facts' }).click()
    await expect(host.locator('.facts__list li')).toHaveCount(3)
  } finally {
    for (const c of party.contexts) await c.close()
  }
})
