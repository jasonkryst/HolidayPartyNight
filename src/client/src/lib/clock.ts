import { useEffect, useState } from 'react'

// Server and device clocks disagree; every snapshot carries serverNow so we can correct.
let offset = 0
/** While the party is paused its clock stands still, so every countdown and animation does too. */
let stoppedAt: number | null = null
export function syncClock(serverNow: number, paused = false) {
  if (!serverNow) return
  const sample = serverNow - Date.now()
  if (paused) { stoppedAt = serverNow; return }
  // Back from a pause: the party's clock is behind by exactly that long, so don't ease into it.
  if (stoppedAt !== null) { stoppedAt = null; offset = sample; return }
  // Smooth to avoid jitter from network delay; snap on big jumps.
  offset = Math.abs(sample - offset) > 2000 ? sample : offset * 0.7 + sample * 0.3
}
export const serverTime = () => stoppedAt ?? Date.now() + offset

/** Seconds remaining until a server timestamp (ms), updated ~10x/second. */
export function useCountdown(endsAt: number | null | undefined) {
  const [left, setLeft] = useState(() => (endsAt ? Math.max(0, (endsAt - serverTime()) / 1000) : 0))
  useEffect(() => {
    if (!endsAt) { setLeft(0); return }
    const tick = () => setLeft(Math.max(0, (endsAt - serverTime()) / 1000))
    tick()
    const id = setInterval(tick, 100)
    return () => clearInterval(id)
  }, [endsAt])
  return left
}
