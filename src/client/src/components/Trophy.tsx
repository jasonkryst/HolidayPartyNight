import type { ReactNode } from 'react'

/** Puts the defending champion's trophy on an avatar (#240). */
export function Trophy({ on, children }: { on: boolean; children: ReactNode }) {
  if (!on) return children
  return <span className="trophied">{children}<span className="trophied__cup" role="img" aria-label="Defending champion">🏆</span></span>
}
