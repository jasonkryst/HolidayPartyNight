// The party's edition (Christmas, Party Night…): its words, avatars, look and sound, all from the
// edition's file on the server. One tab plays one party, so the current edition is a small global
// store. Setting it recolours the page (CSS variables on <html>), swaps the sound pack and music.
import { useEffect, useSyncExternalStore } from 'react'
import { api } from './api'
import { registerAvatars, type AvatarArt } from './avatars'
import { setEditionSound, type Song } from './sound'

/** How the edition looks and sounds, picked from the client's built-in library. */
export interface EditionLook {
  /** Overrides for the palette tokens in tokens.css (e.g. { pine: '#1b1f4a' }). */
  colors?: Record<string, string> | null
  backdrop: 'snow' | 'confetti' | 'leaves' | 'petals' | 'stars' | 'none'
  scoreRail: 'ornaments' | 'balloons'
  sounds: string
}

export interface Edition {
  id: string
  name: string
  label: string
  emoji: string
  avatars: string[]
  avatarArt: AvatarArt[]
  look: EditionLook
  music: Song[]
  /** A tune for the podium, by occasion id (Birthday: "Happy Birthday to You"). */
  finaleSongs?: Record<string, Song>
  words: Record<string, string>
  quickNotes: string[]
  /** Emoji players can float up the TV (the server accepts only these). */
  reactions: string[]
}

let current: Edition | null = null
const cache = new Map<string, Edition>()
const loading = new Map<string, Promise<Edition>>()
const listeners = new Set<() => void>()

export function setEdition(e: Edition) {
  cache.set(e.id, e)
  if (current?.id === e.id && current === e) return
  current = e
  registerAvatars(e.avatarArt)
  applyLook(e)
  setEditionSound(e.look?.sounds ?? 'bells', e.music ?? [])
  listeners.forEach((l) => l())
}

/** Palette overrides currently set on <html>, so switching edition clears the old ones. */
let appliedColors: string[] = []
const HEX = /^#(?:[0-9a-f]{3}|[0-9a-f]{6}|[0-9a-f]{8})$/i

function applyLook(e: Edition) {
  const root = document.documentElement
  root.dataset.edition = e.id
  root.dataset.backdrop = e.look?.backdrop ?? 'snow'
  root.dataset.scoreRail = e.look?.scoreRail ?? 'ornaments'
  for (const name of appliedColors) root.style.removeProperty(`--${name}`)
  appliedColors = []
  // The server validates these too; checked again here because they become CSS.
  for (const [name, value] of Object.entries(e.look?.colors ?? {})) {
    if (!/^[a-z][a-z-]{1,20}$/.test(name) || !HEX.test(value)) continue
    root.style.setProperty(`--${name}`, value)
    appliedColors.push(name)
  }
}

export function loadEdition(id: string): Promise<Edition> {
  const hit = cache.get(id)
  if (hit) { setEdition(hit); return Promise.resolve(hit) }
  let p = loading.get(id)
  if (!p) {
    p = api<Edition>(`/api/editions/${encodeURIComponent(id)}`).finally(() => loading.delete(id))
    loading.set(id, p)
  }
  return p.then((e) => { setEdition(e); return e })
}

/** Wait this long (up to double) before asking for a theme again. */
const RETRY_MS = 3000

const subscribe = (l: () => void) => { listeners.add(l); return () => { listeners.delete(l) } }

/** The current edition; pass an id to load it (returns null until it's loaded). */
export function useEdition(id?: string | null): Edition | null {
  const e = useSyncExternalStore(subscribe, () => current)
  useEffect(() => {
    if (!id || e?.id === id) return
    let timer: ReturnType<typeof setTimeout> | undefined
    let live = true
    // Nothing shows until the theme is here, so keep asking: one lost or refused request must not
    // strand a phone. The random part keeps a roomful of phones from asking all at once.
    const load = () => void loadEdition(id).catch(() => { if (live) timer = setTimeout(load, RETRY_MS * (1 + Math.random())) })
    load()
    return () => { live = false; clearTimeout(timer) }
  }, [id, e?.id])
  if (id && e?.id !== id) return null
  return e
}

/** Shown only before any edition has loaded (e.g. the very first connection). */
const FALLBACK: Record<string, string> = { tvLoading: 'Getting ready…', joining: 'Joining…', connecting: 'Connecting…' }

let today: Promise<Edition> | null = null

/** Today's edition (from /api/config), for pages outside a party: home, host start, Hall of Fame. */
export function useTodayEdition(): Edition | null {
  const e = useEdition()
  useEffect(() => {
    today ??= api<{ edition: Edition; avatarArt?: AvatarArt[] }>('/api/config').then((c) => { registerAvatars(c.avatarArt); return c.edition })
    void today.then((t) => { if (!current) setEdition(t) }).catch(() => { today = null })
  }, [])
  return e
}

export type Words = (key: string, vars?: Record<string, string | number>) => string

/** Fills {placeholders}; an unknown key falls back to itself so nothing ever renders blank. */
export function wordsOf(e: Edition | null): Words {
  return (key, vars) => {
    let s = e?.words[key] ?? FALLBACK[key] ?? key
    if (vars) for (const [k, v] of Object.entries(vars)) s = s.split(`{${k}}`).join(String(v))
    return s
  }
}

/** The current edition's words: w('host') → "Head Elf", w('winTv', { name }) → "Bo wins Christmas!". */
export function useWords(): Words {
  return wordsOf(useEdition())
}
