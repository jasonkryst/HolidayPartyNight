import { useEffect, useState } from 'react'
import { api } from './api'
import { existingProfileId, forgetProfile, onProfileForgotten } from './storage'

export interface GameLine {
  id: string; name: string; icon: string; plays: number; average: number; best: number
  /** Place by average among the players this phone has been at parties with, once there's enough to compare. */
  rank: number | null
  of: number | null
}
export interface PlayerRecord {
  parties: number; wins: number; podiums: number; points: number; bestScore: number
  bestGame: GameLine | null
  games: GameLine[] | null
  editions: { id: string; name: string; emoji: string; parties: number; wins: number; bestScore: number }[] | null
  recent: { endedAt: string | null; edition: string; emoji: string; rank: number | null; score: number; top: { name: string; icon: string; points: number } | null; everyone?: boolean
    /** Their name at that party and what they won there, for printing certificates (#239). */
    name?: string | null; awards?: { icon: string; title: string; why: string }[] | null }[] | null
}

/** Kept until the page is reloaded or another party ends. */
let cached: Promise<PlayerRecord> | null = null

function load(id: string) {
  // In a header, not the address: the id is the only key to the record, and addresses get logged by proxies.
  const p = api<PlayerRecord>('/api/stats/me', { headers: { 'X-Profile-Id': id } })
  cached = p
  p.catch(() => { if (cached === p) cached = null }) // ask again next time
  return p
}

/** Deletes it on the server, then makes this phone forget it. Throws, having changed nothing here, if the server couldn't. */
export async function deletePlayerRecord() {
  const id = existingProfileId()
  if (id) await api<void>('/api/stats/me', { method: 'DELETE', headers: { 'X-Profile-Id': id } })
  cached = null
  forgetProfile()
}

/** This phone's results across every finished party; null until there are any. */
export function usePlayerRecord({ justFinished = false } = {}): PlayerRecord | null {
  const [record, setRecord] = useState<PlayerRecord | null>(null)
  useEffect(() => {
    const id = existingProfileId()
    if (!id) return // never joined a party: nothing to ask about
    if (justFinished) cached = null
    let live = true
    const show = () => { (cached ?? load(id)).then((r) => { if (live) setRecord(r) }).catch(() => {}) }
    // After a party ends, give the server a moment to write the final scores.
    const t = setTimeout(show, justFinished ? 2500 : 0)
    return () => { live = false; clearTimeout(t) }
  }, [justFinished])
  useEffect(() => onProfileForgotten(() => setRecord(null)), [])
  return record && record.parties > 0 ? record : null
}
