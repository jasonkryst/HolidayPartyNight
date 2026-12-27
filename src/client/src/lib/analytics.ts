/**
 * Google Analytics 4, switched on by the server's GA_MEASUREMENT_ID env var (GET /api/analytics).
 * Off = nothing loads. On = gtag.js from Google, page views on route changes, and a few party events.
 *
 * Privacy: kids play this. Never send names, room codes, notes or anything typed: paths are
 * scrubbed (/join/ABCD → /join), no user IDs, and Google Signals / ad personalisation are off.
 * Nothing loads at all if the browser sends Global Privacy Control or Do Not Track, or the visitor
 * switched analytics off on the Privacy page.
 */
type Params = Record<string, string | number | boolean>

declare global {
  interface Window { dataLayer?: unknown[] }
}

let ready: Promise<boolean> | null = null
let measurementId: string | null = null
const OPT_OUT_KEY = 'np.analytics'

/** Why analytics is off for this visitor, if it is: their browser's privacy signal, or their own choice. */
export function analyticsBlockedBy(): 'gpc' | 'dnt' | 'choice' | null {
  const nav = navigator as Navigator & { globalPrivacyControl?: boolean }
  if (nav.globalPrivacyControl === true) return 'gpc'
  if (nav.doNotTrack === '1') return 'dnt'
  try { if (localStorage.getItem(OPT_OUT_KEY) === 'off') return 'choice' } catch { /* storage blocked */ }
  return null
}

/** Remember the visitor's choice. Turning it off also stops Google's script if it already loaded. */
export function setAnalyticsOptOut(off: boolean) {
  try { if (off) localStorage.setItem(OPT_OUT_KEY, 'off'); else localStorage.removeItem(OPT_OUT_KEY) } catch { /* storage blocked */ }
  if (off && measurementId) (window as unknown as Record<string, boolean>)[`ga-disable-${measurementId}`] = true
}
// gtag's own queue: calls made before the script arrives are replayed when it loads.
function gtag(..._args: unknown[]) {
  // gtag.js expects the Arguments object itself, not an array.
  // eslint-disable-next-line prefer-rest-params
  ;(window.dataLayer ??= []).push(arguments)
}

/** Room codes and other ids never leave the device. */
export function scrubPath(path: string): string {
  if (path.startsWith('/join/')) return '/join'
  if (path.startsWith('/admin')) return '/admin'
  return path
}

export function initAnalytics(): Promise<boolean> {
  if (analyticsBlockedBy()) return Promise.resolve(false)
  ready ??= fetch('/api/analytics')
    .then((r) => (r.ok ? r.json() : null))
    .then((cfg: { googleMeasurementId?: string | null } | null) => {
      const id = cfg?.googleMeasurementId
      if (!id || !/^G-[A-Z0-9]{4,20}$/.test(id)) return false
      measurementId = id
      gtag('js', new Date())
      const page = scrubPath(location.pathname)
      gtag('config', id, {
        send_page_view: false, // the router sends them, with scrubbed paths
        // gtag would otherwise attach the real URL (with the room code) to every hit.
        page_location: location.origin + page,
        page_path: page,
        allow_google_signals: false,
        allow_ad_personalization_signals: false,
      })
      const s = document.createElement('script')
      s.async = true
      s.src = `https://www.googletagmanager.com/gtag/js?id=${encodeURIComponent(id)}`
      document.head.appendChild(s)
      return true
    })
    .catch(() => false)
  return ready
}

export function trackPage(path: string) {
  void initAnalytics().then((on) => {
    if (!on || analyticsBlockedBy()) return
    const page = scrubPath(path)
    // 'set' so later events on this page carry the scrubbed URL too.
    gtag('set', { page_path: page, page_location: location.origin + page })
    gtag('event', 'page_view', { page_title: document.title })
  })
}

export function track(name: string, params: Params = {}) {
  void initAnalytics().then((on) => { if (on && !analyticsBlockedBy()) gtag('event', name, params) })
}
