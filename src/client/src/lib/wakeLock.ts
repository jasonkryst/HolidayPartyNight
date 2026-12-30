import { useEffect } from 'react'

// Screen Wake Lock (#63): keep the TV awake while a party is open, and phones awake during a game.
// Browsers drop the lock whenever the tab is hidden, so it's asked for again when it comes back.
// Where the API is missing or refuses (no HTTPS, low battery, old browser), nothing happens.

type Sentinel = { released: boolean; release: () => Promise<void>; addEventListener: (type: 'release', fn: () => void) => void }
type WakeLockApi = { request: (type: 'screen') => Promise<Sentinel> }

const api = (): WakeLockApi | undefined => (navigator as Navigator & { wakeLock?: WakeLockApi }).wakeLock

/** Holds a screen wake lock while `active` is true and the page is visible. */
export function useWakeLock(active: boolean) {
  useEffect(() => {
    const wakeLock = api()
    if (!active || !wakeLock) return
    let sentinel: Sentinel | null = null
    let asking = false
    let stopped = false

    const acquire = async () => {
      if (stopped || asking || document.visibilityState !== 'visible' || (sentinel && !sentinel.released)) return
      asking = true
      try {
        const s = await wakeLock.request('screen')
        if (stopped) { void s.release().catch(() => {}); return }
        sentinel = s
      } catch {
        // Refused (e.g. battery saver) or not allowed here: the screen may sleep, the party still works.
      } finally {
        asking = false
      }
    }
    const onVisible = () => { if (document.visibilityState === 'visible') void acquire() }

    void acquire()
    document.addEventListener('visibilitychange', onVisible)
    return () => {
      stopped = true
      document.removeEventListener('visibilitychange', onVisible)
      if (sentinel && !sentinel.released) void sentinel.release().catch(() => {})
      sentinel = null
    }
  }, [active])
}
