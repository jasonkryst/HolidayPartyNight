import { expect, test, type Browser, type BrowserContext, type Page } from '@playwright/test'

export const TV = { viewport: { width: 1920, height: 1080 } }
export const PHONE = { viewport: { width: 390, height: 844 }, isMobile: true, hasTouch: true, deviceScaleFactor: 2 }
/** The smallest phone we support. */
export const SMALL_PHONE = { ...PHONE, viewport: { width: 320, height: 568 } }

/**
 * Fails the test on any script error or console error, which includes the browser's
 * Content-Security-Policy violations ("Refused to load…"): the CSP must never block our own app.
 */
export function watchErrors(page: Page, errors: string[] = []): string[] {
  page.on('pageerror', (e) => errors.push(`pageerror: ${e.message}`))
  page.on('console', (m) => { if (m.type() === 'error') errors.push(`console: ${m.text()}`) })
  return errors
}

/**
 * A home's IP address, to send as X-Forwarded-For. The app believes it from the private network the tests
 * run on, as it does from the real reverse proxy. A retry runs in a new worker, so it gets addresses
 * whose rate limits aren't used up.
 */
export const address = (n: number) => `198.18.${test.info().workerIndex % 256}.${n}`

export interface Party { tv: Page; code: string; contexts: BrowserContext[]; errors: string[] }

/** The TV starts a party: returns its page and the room code. `before` runs on the TV page before it opens (e.g. to set its clock). */
export async function startParty(browser: Browser, before?: (tv: Page) => Promise<void>): Promise<Party> {
  const ctx = await browser.newContext({ ...TV, timezoneId: 'America/Chicago' })
  const tv = await ctx.newPage()
  const errors = watchErrors(tv)
  if (before) await before(tv)
  await tv.goto('/host')
  await tv.getByRole('button', { name: 'Start a party' }).click()
  const codeEl = tv.locator('.lobby__codevalue')
  await expect(codeEl).toHaveText(/^[A-Z]{4}$/)
  return { tv, code: (await codeEl.innerText()).trim(), contexts: [ctx], errors }
}

/** A phone joins the party with this name (and the first free avatar). */
export async function joinPhone(browser: Browser, party: Party, name: string, device = PHONE): Promise<Page> {
  const ctx = await browser.newContext(device)
  party.contexts.push(ctx)
  const phone = await ctx.newPage()
  watchErrors(phone, party.errors)
  await phone.goto(`/join/${party.code}`)
  await phone.locator('#name').fill(name)
  await expect(phone.locator('.avatar-pick input:not(:disabled)').first()).toBeVisible()
  await phone.getByRole('button', { name: 'Join the party' }).click()
  // Joined: the form is gone and the phone's header shows the player (the first one becomes host).
  await expect(phone.locator('#name')).toHaveCount(0)
  await expect(phone.getByRole('banner')).toContainText(name)
  return phone
}

/** Leaves only this game ticked in the host's lobby. */
export async function playOnly(host: Page, name: string) {
  const box = (n: string | RegExp) => host.locator('.picker__row', { has: host.getByText(n, { exact: true }) }).getByRole('checkbox')
  if (!(await box(name).isChecked())) await box(name).click()
  await expect(box(name)).toBeChecked()
  const others = host.locator('.picker__row--on', { hasNot: host.getByText(name, { exact: true }) })
  for (let left = await others.count(); left > 0; left--) {
    await others.first().getByRole('checkbox').click()
    await expect(others).toHaveCount(left - 1)
  }
}

/** Controls in the main area whose bottom edge is under the dock (or off screen) before any scrolling. */
export function coveredControls(page: Page) {
  return page.evaluate(() => {
    window.scrollTo(0, 0)
    const dockTop = document.querySelector('.phone__dock')!.getBoundingClientRect().top
    return [...document.querySelectorAll('.phone__main :is(button, input, textarea, select)')]
      .filter((e) => e.getBoundingClientRect().height > 0 && e.getBoundingClientRect().bottom > dockTop + 1)
      .map((e) => (e.textContent || e.getAttribute('aria-label') || e.tagName).trim())
  })
}

/** The TV sizes we support: a 4K TV at 300% Windows scaling (short window), a real 4K one, and 1080p. */
export const TV_SIZES = [{ width: 1280, height: 610 }, { width: 3840, height: 2160 }, { width: 1920, height: 1080 }]

/** Resizes the TV. It goes full screen when a party starts, and a full-screen window can't be resized. */
export async function resizeTv(tv: Page, size: { width: number; height: number }) {
  await tv.evaluate(() => (document.fullscreenElement ? document.exitFullscreen() : undefined))
  await tv.setViewportSize(size)
}

/** The edition-driven look currently applied to a page. */
export function lookOf(page: Page) {
  return page.evaluate(() => {
    const r = document.documentElement
    return {
      edition: r.dataset.edition,
      backdrop: r.dataset.backdrop,
      scoreRail: r.dataset.scoreRail,
      inlinePine: r.style.getPropertyValue('--pine'),
      pine: getComputedStyle(r).getPropertyValue('--pine').trim(),
    }
  })
}
