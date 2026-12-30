import { expect, test } from '@playwright/test'
import { PHONE, watchErrors } from './support'

test.use(PHONE)

test('pages load with security headers and no CSP violations', async ({ page }) => {
  const errors = watchErrors(page)
  const res = await page.goto('/')
  const h = res!.headers()
  expect(h['content-security-policy']).toContain("default-src 'self'")
  expect(h['content-security-policy']).toContain("frame-ancestors 'self'")
  expect(h['content-security-policy']).toContain("object-src 'none'")
  expect(h['content-security-policy']).toContain("manifest-src 'self'")
  expect(h['content-security-policy']).toContain("worker-src 'none'")
  expect(h['permissions-policy']).toContain('screen-wake-lock=(self)')
  expect(h['x-content-type-options']).toBe('nosniff')
  expect(h['referrer-policy']).toBe('same-origin')

  await expect(page.getByRole('link', { name: 'Privacy' })).toBeVisible()
  for (const [path, heading] of [['/hall-of-fame', 'Hall of Fame'], ['/privacy', 'Privacy'], ['/terms', 'Terms']]) {
    await page.goto(path)
    await expect(page.getByRole('heading', { level: 1 })).toContainText(heading)
  }
  expect(errors).toEqual([])
})

test("the page wears today's edition from the server", async ({ page, request }) => {
  const config = await (await request.get('/api/config')).json()
  await page.goto('/')
  const html = page.locator('html')
  await expect(html).toHaveAttribute('data-edition', config.edition.id)
  await expect(html).toHaveAttribute('data-backdrop', config.edition.look.backdrop)
  // Every edition's avatar art is served, so old games keep their faces.
  expect(config.avatarArt.length).toBeGreaterThanOrEqual(config.edition.avatars.length)
})

test('the Hall of Fame ignores an unknown edition filter', async ({ page, request }) => {
  const res = await request.get('/api/hall-of-fame?edition=%27%3B%20drop%20table%20games')
  expect(res.ok()).toBeTruthy()
  expect((await res.json()).edition).toBeNull()
  await page.goto('/hall-of-fame?edition=nope')
  await expect(page.getByRole('heading', { name: 'Hall of Fame' })).toBeVisible()
})

test('HTTPS pages carry one two-year HSTS header, and plain HTTP none', async ({ request }) => {
  const hsts = async (proto: string) => (await request.get('/', { headers: { 'X-Forwarded-Proto': proto, 'X-Forwarded-Host': 'party.example.com' } }))
    .headersArray().filter((h) => h.name.toLowerCase() === 'strict-transport-security').map((h) => h.value)
  expect(await hsts('https')).toEqual(['max-age=63072000'])
  expect(await hsts('http')).toEqual([])
})
