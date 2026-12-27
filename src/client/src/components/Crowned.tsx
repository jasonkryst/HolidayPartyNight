import type { ReactNode } from 'react'

/** Puts the guest of honor's crown on an avatar. */
export function Crowned({ on, children }: { on: boolean; children: ReactNode }) {
  if (!on) return children
  return <span className="crowned">{children}<span className="crowned__crown" role="img" aria-label="Guest of honor">👑</span></span>
}
