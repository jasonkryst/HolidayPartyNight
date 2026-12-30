import { expect, test, type Page } from '@playwright/test'
import { joinPhone, playOnly, resizeTv, SMALL_PHONE, startParty, TV_SIZES } from './support'

const MAX_PLAYERS = 16 // Room.MaxPlayers (issue #10)

/** Ornaments that stick out of the TV's window or overlap their neighbour. */
function crowdedOrnaments(tv: Page) {
  return tv.evaluate(() => {
    const boxes = [...document.querySelectorAll('.garland .ornament')].map((e) => e.getBoundingClientRect())
    const problems: string[] = []
    boxes.forEach((b, i) => {
      if (b.left < 0 || b.right > window.innerWidth + 0.5) problems.push(`#${i + 1} is off screen`)
      if (i > 0 && b.left < boxes[i - 1].right - 0.5) problems.push(`#${i + 1} overlaps #${i}`)
    })
    return { count: boxes.length, problems }
  })
}

test('a party of sixteen: everyone fits on the TV, and a seventeenth phone is turned away', async ({ browser }) => {
  test.setTimeout(240_000)
  const party = await startParty(browser)
  try {
    const phones: Page[] = []
    for (let i = 1; i <= MAX_PLAYERS; i++) phones.push(await joinPhone(browser, party, `Elf ${i}`, SMALL_PHONE))
    await expect(party.tv.locator('.lobby__count')).toHaveText(new RegExp(`^${MAX_PLAYERS} of ${MAX_PLAYERS} `))

    // Every phone got its own avatar.
    const avatars = await party.tv.locator('.garland .ornament .avatar').evaluateAll((els) => els.map((e) => e.getAttribute('aria-label') ?? e.textContent))
    expect(new Set(avatars).size).toBe(MAX_PLAYERS)

    // On the smallest phone, the face shrinks so all sixteen chips sit above the dock.
    const last = phones[MAX_PLAYERS - 1]
    const fit = await last.evaluate(() => {
      window.scrollTo(0, 0)
      const dock = document.querySelector('.phone__dock')!.getBoundingClientRect().top
      const chips = [...document.querySelectorAll('.phone__lobby .chips li')].map((e) => e.getBoundingClientRect().bottom)
      const me = document.querySelector('.phone__lobby-me .avatar')!.getBoundingClientRect().width
      return { chips: chips.length, below: chips.filter((b) => b > dock + 1).length, me }
    })
    expect(fit).toMatchObject({ chips: MAX_PLAYERS, below: 0 })
    expect(fit.me).toBeLessThan(120) // smaller than a small party's face...
    expect(fit.me).toBeGreaterThanOrEqual(55) // ...but never tiny

    // One more: the join page says it's full and won't let them in.
    const ctx = await browser.newContext(SMALL_PHONE)
    party.contexts.push(ctx)
    const late = await ctx.newPage()
    await late.goto(`/join/${party.code}`)
    await expect(late.getByText(/This party is full/)).toBeVisible()
    await late.locator('#name').fill('Late Larry')
    await expect(late.getByRole('button', { name: 'Join the party' })).toBeDisabled()

    for (const size of TV_SIZES) {
      await resizeTv(party.tv, size)
      await expect.poll(() => crowdedOrnaments(party.tv), { message: `lobby at ${size.width}×${size.height}` }).toEqual({ count: MAX_PLAYERS, problems: [] })
    }

    // In a game the garland is shorter; it must still hold everyone.
    const host = phones[0]
    await playOnly(host, 'Reindeer Quiz')
    await host.getByRole('button', { name: /Start the party/ }).click()
    await host.getByRole('button', { name: 'Next', exact: true }).click()
    await expect(party.tv.locator('.tv--playing')).toBeVisible()
    for (const size of TV_SIZES) {
      await resizeTv(party.tv, size)
      await expect.poll(() => crowdedOrnaments(party.tv), { message: `playing at ${size.width}×${size.height}` }).toEqual({ count: MAX_PLAYERS, problems: [] })
    }
    expect(party.errors).toEqual([])
  } finally {
    for (const c of party.contexts) await c.close()
  }
})
