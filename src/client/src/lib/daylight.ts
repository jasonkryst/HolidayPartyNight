import { useCallback, useEffect, useState } from 'react'

// Daytime mode (#132): a light TV background for bright rooms. Per screen, remembered on that screen.
// Auto (the default) follows this display's own clock; Day or Evening fixes it.
const KEY = 'np.tv.daylight'

export type DaylightMode = 'auto' | 'day' | 'night'

/** Auto mode is light from 07:00 until 18:00, local time on the display. */
export const DAY_STARTS = 7
export const DAY_ENDS = 18

export function isDaytime(now: Date): boolean {
  const h = now.getHours()
  return h >= DAY_STARTS && h < DAY_ENDS
}

export function savedDaylightMode(): DaylightMode {
  try {
    const v = localStorage.getItem(KEY)
    return v === 'day' || v === 'night' ? v : 'auto'
  } catch {
    return 'auto'
  }
}

const NEXT: Record<DaylightMode, DaylightMode> = { auto: 'day', day: 'night', night: 'auto' }

/**
 * Daytime mode for a TV or watch screen: its setting, whether it's light right now, and a button
 * handler that steps Auto → Day → Evening. While mounted it sets <html data-daylight="on"> when
 * light (read by styles/daylight.css); unmounting removes it, so phones and other pages never change.
 */
export function useDaylight(): { mode: DaylightMode; light: boolean; cycle: () => void } {
  const [mode, setMode] = useState(savedDaylightMode)
  const [clockSaysDay, setClockSaysDay] = useState(() => isDaytime(new Date()))
  const light = mode === 'day' || (mode === 'auto' && clockSaysDay)

  // Auto: look at the clock every minute, so a party that runs into the evening dims by itself.
  useEffect(() => {
    if (mode !== 'auto') return
    const id = window.setInterval(() => setClockSaysDay(isDaytime(new Date())), 60_000)
    return () => window.clearInterval(id)
  }, [mode])

  useEffect(() => {
    const root = document.documentElement
    if (light) root.dataset.daylight = 'on'
    else delete root.dataset.daylight
    return () => { delete root.dataset.daylight }
  }, [light])

  useEffect(() => {
    try { if (mode === 'auto') localStorage.removeItem(KEY); else localStorage.setItem(KEY, mode) } catch { /* private mode: just this visit */ }
  }, [mode])

  const cycle = useCallback(() => {
    setClockSaysDay(isDaytime(new Date()))
    setMode((m) => NEXT[m])
  }, [])
  return { mode, light, cycle }
}
