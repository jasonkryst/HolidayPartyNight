// Avatar art (an emoji on a coloured disc) comes from the server: each edition file defines its own
// avatars (Core/Editions/Data/*.json), and /api/config sends every edition's, so old games in the
// Hall of Fame keep their faces. Components re-render when art arrives (useAvatar).
import { useSyncExternalStore } from 'react'

export interface AvatarArt { id: string; emoji: string; label: string; color: string }

const art = new Map<string, AvatarArt>()
const listeners = new Set<() => void>()
let version = 0

/** Shown for an id we have no art for (yet): a neutral disc. */
const UNKNOWN: AvatarArt = { id: '?', emoji: '🙂', label: 'Player', color: '#8a8f98' }

export function registerAvatars(list: readonly AvatarArt[] | undefined | null) {
  if (!list?.length) return
  let changed = false
  for (const a of list) {
    const old = art.get(a.id)
    if (!old || old.emoji !== a.emoji || old.color !== a.color || old.label !== a.label) { art.set(a.id, a); changed = true }
  }
  if (changed) { version++; listeners.forEach((l) => l()) }
}

export const avatarOf = (id: string): AvatarArt => art.get(id) ?? { ...UNKNOWN, id }

const subscribe = (l: () => void) => { listeners.add(l); return () => { listeners.delete(l) } }

/** An avatar's art, updating when the server's art arrives. */
export function useAvatar(id: string): AvatarArt {
  useSyncExternalStore(subscribe, () => version)
  return avatarOf(id)
}
