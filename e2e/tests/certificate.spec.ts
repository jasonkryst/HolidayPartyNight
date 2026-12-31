import { expect, test, type Page } from '@playwright/test'
import { joinPhone, playOnly, SMALL_PHONE, startParty } from './support'

// #239: each player prints their own award certificate, at the party's end and later from their record.

/** Counts calls to window.print instead of opening the dialog. */
const stubPrint = (p: Page) => p.evaluate(() => {
  const w = window as unknown as { printed: number }
  w.printed = 0
  window.print = () => { w.printed++ }
})
const printed = (p: Page) => p.evaluate(() => (window as unknown as { printed: number }).printed)

/** Pages in a PDF Chromium made (one /Type /Page object per page). */
const pageCount = (pdf: Buffer) => (pdf.toString('latin1').match(/\/Type\s*\/Page(?!s)/g) ?? []).length

/**
 * Prints the certificate to a PDF on each paper size, pressing the button each time (making a PDF ends a
 * print, so the certificate leaves the page after each one, as it does after real printing). Before each
 * PDF, checks what the printer gets: the app hidden, one certificate, laid out inside the page.
 */
async function printEach(p: Page, button: () => Promise<void>, shot?: string) {
  const sheets = []
  for (const format of ['A4', 'Letter'] as const) {
    await button()
    await p.emulateMedia({ media: 'print' })
    const size = format === 'A4' ? { width: 794, height: 1123 } : { width: 816, height: 1056 } // CSS px at 96 dpi
    const was = p.viewportSize()!
    await p.setViewportSize(size)
    const sheet = await p.evaluate(() => {
      const c = document.querySelector('.certificate')
      const box = c?.getBoundingClientRect()
      return {
        app: getComputedStyle(document.getElementById('root')!).display,
        count: document.querySelectorAll('.certificate').length,
        visible: !!box && box.width > 300 && box.height > 300,
        text: c?.textContent ?? '',
      }
    })
    if (shot && format === 'A4') await p.screenshot({ path: shot })
    const pages = pageCount(await p.pdf({ format }))
    await p.setViewportSize(was)
    await p.emulateMedia({ media: 'screen' })
    sheets.push({ format, pages, ...sheet })
  }
  return sheets
}

test('print my award certificate at the end and later from my record, one page on A4 and Letter', async ({ browser }) => {
  test.setTimeout(120_000)
  const party = await startParty(browser)
  try {
    const host = await joinPhone(browser, party, 'Hal', SMALL_PHONE)
    const bo = await joinPhone(browser, party, 'Bo the Brave', SMALL_PHONE)
    host.on('dialog', (d) => d.accept())
    // Everyone gets an award, so Bo is sure to have one.
    await host.getByRole('radio', { name: /Everyone gets an award/ }).click()
    await playOnly(host, 'Reindeer Quiz')
    await host.getByRole('button', { name: /Start the party/ }).click()
    await host.getByRole('button', { name: 'Next', exact: true }).click()
    await host.getByRole('contentinfo').getByRole('button', { name: 'End party' }).click()

    const award = bo.locator('.award--phone')
    await expect(award).toHaveCount(1)
    const title = await award.locator('.award__title').innerText()
    // Nothing printable shows on screen until asked.
    await expect(bo.locator('.certificate')).toHaveCount(0)

    await stubPrint(bo)
    const print = award.getByRole('button', { name: `Print the ${title} certificate` })
    await print.click()
    await expect.poll(() => printed(bo)).toBe(1)
    await expect(bo.locator('.certificate')).toBeHidden() // in the page for the printer, invisible on screen
    for (const sheet of await printEach(bo, () => print.click(), process.env.CERT_SHOT)) {
      expect(sheet, sheet.format).toMatchObject({ app: 'none', count: 1, visible: true, pages: 1 })
      expect(sheet.text).toContain('Bo the Brave')
      expect(sheet.text).toContain(title)
      expect(sheet.text).toMatch(/Christmas|Party Night/)
      expect(sheet.text).toContain(String(new Date().getFullYear()))
    }

    // Later, from the record on the home page: the same award, under the name they played as.
    await bo.goto('/')
    await stubPrint(bo)
    await bo.getByRole('button', { name: /See my record/ }).click()
    const later = bo.getByRole('dialog').getByRole('button', { name: `Print the ${title} certificate` })
    await later.click()
    await expect.poll(() => printed(bo)).toBe(1)
    for (const sheet of await printEach(bo, () => later.click())) {
      expect(sheet, sheet.format).toMatchObject({ app: 'none', count: 1, visible: true, pages: 1 })
      expect(sheet.text).toContain('Bo the Brave')
      expect(sheet.text).toContain(title)
    }
    expect(party.errors).toEqual([])
  } finally {
    for (const c of party.contexts) await c.close()
  }
})

test('a very long name still fits one page', async ({ browser }) => {
  test.setTimeout(90_000)
  const party = await startParty(browser)
  try {
    const host = await joinPhone(browser, party, 'Hal', SMALL_PHONE)
    const name = 'WWWWWWWWWWWWWWWW' // Room.MaxNameLength (16) of the widest letter
    const long = await joinPhone(browser, party, name, SMALL_PHONE)
    host.on('dialog', (d) => d.accept())
    await host.getByRole('radio', { name: /Everyone gets an award/ }).click()
    await playOnly(host, 'Reindeer Quiz')
    await host.getByRole('button', { name: /Start the party/ }).click()
    await host.getByRole('button', { name: 'Next', exact: true }).click()
    await host.getByRole('contentinfo').getByRole('button', { name: 'End party' }).click()
    await stubPrint(long)
    const print = long.locator('.award--phone').getByRole('button', { name: /^Print the .* certificate$/ })
    for (const sheet of await printEach(long, () => print.click(), process.env.CERT_SHOT_LONG)) {
      expect(sheet, sheet.format).toMatchObject({ count: 1, visible: true, pages: 1 })
      expect(sheet.text).toContain(name)
    }
    expect(party.errors).toEqual([])
  } finally {
    for (const c of party.contexts) await c.close()
  }
})
