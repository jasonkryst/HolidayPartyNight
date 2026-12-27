import { expect, test } from '@playwright/test'
import { watchErrors } from './support'

// The admin the app was started with (Admin__Username / Admin__Password). CI uses throwaway values.
const USER = process.env.ADMIN_USERNAME ?? 'admin'
const PASSWORD = process.env.ADMIN_PASSWORD ?? ''

test('admin signs in and previews which edition a date gets', async ({ page }) => {
  test.skip(!PASSWORD, 'set ADMIN_PASSWORD to the running app\'s admin password')
  const errors = watchErrors(page)
  await page.goto('/admin/editions')
  await page.locator('input[autocomplete="username"]').fill(USER)
  await page.locator('input[type="password"]').fill(PASSWORD)
  await page.getByRole('button', { name: /Sign in|Log in/ }).click()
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
