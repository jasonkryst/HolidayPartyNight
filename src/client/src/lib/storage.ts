import type { FamilyFact } from './types'

// Remember who you are per room, so a locked phone or refresh rejoins the same seat.

const key = (code: string) => `np.player.${code.toUpperCase()}`

export interface SavedPlayer { token: string; name: string; avatar: string }

export const savedPlayer = (code: string): SavedPlayer | null => {
  try { return JSON.parse(localStorage.getItem(key(code)) ?? 'null') } catch { return null }
}
export const savePlayer = (code: string, p: SavedPlayer) => localStorage.setItem(key(code), JSON.stringify(p))
export const forgetPlayer = (code: string) => localStorage.removeItem(key(code))

export const lastProfile = (): { name: string; avatar: string } | null => {
  try { return JSON.parse(localStorage.getItem('np.profile') ?? 'null') } catch { return null }
}
export const saveProfile = (name: string, avatar: string) => localStorage.setItem('np.profile', JSON.stringify({ name, avatar }))

// A random id that stays on this phone across parties, so the Hall of Fame can show "your record".
export const existingProfileId = (): string | null => {
  const id = localStorage.getItem('np.profileId')
  return id && /^[0-9a-f-]{36}$/i.test(id) ? id : null
}
export const profileId = (): string => {
  let id = existingProfileId()
  if (!id) {
    const b = crypto.getRandomValues(new Uint8Array(16))
    b[6] = (b[6] & 0x0f) | 0x40
    b[8] = (b[8] & 0x3f) | 0x80
    const h = [...b].map((x) => x.toString(16).padStart(2, '0')).join('')
    id = `${h.slice(0, 8)}-${h.slice(8, 12)}-${h.slice(12, 16)}-${h.slice(16, 20)}-${h.slice(20)}`
    localStorage.setItem('np.profileId', id)
  }
  return id
}

const FORGOTTEN = 'np:profile-forgotten'

/** After deleting the record: this phone forgets who it was. A party it's in now keeps its seat. */
export function forgetProfile() {
  const here = /^\/join\/([a-z]{4})\b/i.exec(window.location.pathname)?.[1]
  const seats = Object.keys(localStorage).filter((k) => k.startsWith('np.player.') && k !== (here && key(here)))
  for (const k of ['np.profileId', 'np.profile', ...seats]) localStorage.removeItem(k)
  window.dispatchEvent(new Event(FORGOTTEN))
}
export const onProfileForgotten = (f: () => void) => {
  window.addEventListener(FORGOTTEN, f)
  return () => window.removeEventListener(FORGOTTEN, f)
}

// Family facts typed for a Reunion, so they can be written days early and loaded into a later party.
const FACTS = 'np.familyFacts'
export const savedFacts = (): FamilyFact[] => {
  try {
    const list: unknown = JSON.parse(localStorage.getItem(FACTS) ?? '[]')
    const isFact = (f: unknown): f is FamilyFact =>
      typeof f === 'object' && f !== null && ['question', 'answer', 'wrong1', 'wrong2'].every((k) => typeof (f as Record<string, unknown>)[k] === 'string')
    return Array.isArray(list) ? list.filter(isFact) : []
  } catch { return [] }
}
export const saveFacts = (facts: FamilyFact[]) => {
  try {
    if (facts.length) localStorage.setItem(FACTS, JSON.stringify(facts))
    else localStorage.removeItem(FACTS)
  } catch { /* storage is full or off: the party still has them */ }
}

// The TV keeps its host token for the session (refreshing the TV keeps the party).
export interface SavedHost { code: string; hostToken: string }
export const savedHost = (): SavedHost | null => {
  try { return JSON.parse(sessionStorage.getItem('np.host') ?? 'null') } catch { return null }
}
export const saveHost = (h: SavedHost | null) =>
  h ? sessionStorage.setItem('np.host', JSON.stringify(h)) : sessionStorage.removeItem('np.host')

// A watch screen keeps its token for the session, so a refresh keeps watching after the link's #token is cleared.
export interface SavedWatch { code: string; token: string }
export const savedWatch = (code: string): SavedWatch | null => {
  try {
    const w = JSON.parse(sessionStorage.getItem('np.watch') ?? 'null') as SavedWatch | null
    return w && w.code === code ? w : null
  } catch { return null }
}
export const saveWatch = (w: SavedWatch | null) => {
  try { if (w) sessionStorage.setItem('np.watch', JSON.stringify(w)); else sessionStorage.removeItem('np.watch') } catch { /* private mode: no refresh, still works */ }
}
