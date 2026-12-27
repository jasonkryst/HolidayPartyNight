import { expect, test } from '@playwright/test'
import { watchErrors } from './support'

// The admin the app was started with (Admin__Username / Admin__Password). CI uses throwaway values.
const USER = process.env.ADMIN_USERNAME ?? 'admin'
const PASSWORD = process.env.ADMIN_PASSWORD ?? ''

async function signIn(page: import('@playwright/test').Page, path: string) {
  await page.goto(path)
  await page.locator('input[autocomplete="username"]').fill(USER)
  await page.locator('input[type="password"]').fill(PASSWORD)
  await page.getByRole('button', { name: /Sign in|Log in/ }).click()
}

test('admin signs in and previews which edition a date gets', async ({ page }) => {
  test.skip(!PASSWORD, 'set ADMIN_PASSWORD to the running app\'s admin password')
  const errors = watchErrors(page)
  await signIn(page, '/admin/editions')
  await expect(page.getByRole('heading', { name: 'Preview a date' })).toBeVisible()
  // Before signing in, the page's session check is answered 401 by design; only count errors after.
  errors.length = 0

  const preview = page.locator('section', { has: page.getByRole('heading', { name: 'Preview a date' }) })
  for (const [date, edition, reason] of [
    ['2027-11-25', 'Party Night', 'fallback'],
    ['2027-11-26', 'Christmas', 'calendar'],
    ['2028-01-06', 'Christmas', 'calendar'],
    ['2028-01-07', 'Party Night', 'fallback'],
  ]) {
    await page.getByLabel('Preview date').fill(date)
    await expect(preview.locator('p strong').last()).toContainText(edition)
    await expect(preview.locator('p').last()).toContainText(reason)
  }

  // Admin pages need the session: a fresh browser is sent to sign in.
  const anon = await page.context().browser()!.newContext()
  const res = await anon.request.get('/api/admin/editions')
  expect(res.status()).toBe(401)
  await anon.close()
  expect(errors).toEqual([])
})

test('Questions: pick the edition first, and games use its names', async ({ page }) => {
  test.skip(!PASSWORD, 'set ADMIN_PASSWORD to the running app\'s admin password')
  const errors = watchErrors(page)
  await signIn(page, '/admin/content')
  const games = page.getByRole('complementary', { name: 'Games' })
  const edition = games.getByLabel('Edition', { exact: true })
  await expect(edition).toBeVisible()
  errors.length = 0 // the pre-sign-in session check answers 401 by design

  await edition.selectOption('party-night')
  await expect(games.getByRole('group', { name: 'In this edition' }).getByRole('button', { name: /Quick Quiz/ })).toBeVisible()
  await expect(games.getByRole('button', { name: /Reindeer Quiz/ })).toHaveCount(0)
  await expect(games.getByRole('group', { name: 'TV ticker' })).toBeVisible()

  await games.getByRole('button', { name: /Quick Quiz/ }).click()
  await expect(page.getByRole('heading', { level: 1 })).toContainText('Quick Quiz')
  await expect(page.getByText(/One game, one pool of questions: Trivia quiz · 🎄 Reindeer Quiz · 🎉 Quick Quiz/)).toBeVisible()

  await edition.selectOption('christmas')
  await expect(page.getByRole('heading', { level: 1 })).toContainText('Reindeer Quiz')

  await edition.selectOption('')
  await expect(page.getByRole('heading', { level: 1 })).toContainText('Trivia quiz')
  await expect(games.getByRole('group', { name: 'Games' }).getByRole('button', { name: /Trivia quiz/ })).toBeVisible()

  // The choice is remembered.
  await page.reload()
  await expect(page.getByRole('complementary', { name: 'Games' }).getByLabel('Edition', { exact: true })).toHaveValue('')
  expect(errors).toEqual([])
})

test('Questions: the game list and the questions scroll separately', async ({ page }) => {
  test.skip(!PASSWORD, 'set ADMIN_PASSWORD to the running app\'s admin password')
  await page.setViewportSize({ width: 1280, height: 720 })
  await signIn(page, '/admin/content')
  const games = page.getByRole('complementary', { name: 'Games' })
  const questions = page.locator('.admin__panel')
  await games.getByRole('button', { name: /Quiz/ }).first().click()
  await expect(questions.locator('tbody tr').nth(20)).toBeAttached()
  const top = (l: typeof games) => l.evaluate((e) => e.scrollTop)

  // The page itself doesn't scroll; each panel does, without moving the other.
  expect(await page.evaluate(() => document.documentElement.scrollHeight - window.innerHeight)).toBeLessThanOrEqual(0)
  await questions.hover()
  await page.mouse.wheel(0, 600)
  await expect.poll(() => top(questions)).toBeGreaterThan(300)
  expect(await top(games)).toBe(0)
  const before = await top(questions)
  await games.hover()
  await page.mouse.wheel(0, 200)
  await expect.poll(() => top(games)).toBeGreaterThan(50)
  expect(await top(questions)).toBe(before)

  // Editing an item far down the list brings the form into the panel and leaves the page still.
  await questions.getByRole('button', { name: 'Edit' }).nth(15).click()
  await expect(questions.getByRole('heading', { name: 'Edit item' })).toBeInViewport({ ratio: 1 })
  await page.waitForTimeout(700) // the smooth scroll
  expect(await page.evaluate(() => [window.scrollY, document.documentElement.scrollHeight - window.innerHeight])).toEqual([0, 0])

  // Another game starts at the top.
  await games.getByRole('button').nth(5).click()
  await expect.poll(() => top(questions)).toBe(0)

  // Phones keep one page scroll and pick the game from a menu.
  await page.setViewportSize({ width: 320, height: 568 })
  await expect(games).toBeHidden()
  expect(await questions.evaluate((e) => getComputedStyle(e).overflowY)).toBe('visible')
})
