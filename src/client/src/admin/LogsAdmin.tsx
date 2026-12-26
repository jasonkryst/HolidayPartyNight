import { useCallback, useEffect, useState } from 'react'
import { api } from '../lib/api'

interface Entry { time: string; level: string; category: string; message: string; exception: string | null }

const LEVELS = [['', 'Everything'], ['Warning', 'Warnings + errors'], ['Error', 'Errors only']] as const
const CATEGORIES = [
  ['', 'All'],
  ['Audit', '🔐 Admin actions'],
  ['Games', '🎲 Parties'],
  ['Connections', '📶 Connections'],
  ['Client', '📱 Phones & TVs'],
  ['Http', '🌐 Requests'],
] as const
const ICON: Record<string, string> = { Critical: '🛑', Error: '🛑', Warning: '⚠️', Information: 'ℹ️' }

/** Admin → Logs: recent warnings, errors and the app's own events, kept in memory since the last restart. */
export function LogsAdmin() {
  const [entries, setEntries] = useState<Entry[] | null>(null)
  const [capacity, setCapacity] = useState(0)
  const [level, setLevel] = useState('')
  const [category, setCategory] = useState('')
  const [q, setQ] = useState('')
  const [live, setLive] = useState(true)
  const [error, setError] = useState<string | null>(null)

  const load = useCallback(() => {
    const p = new URLSearchParams()
    if (level) p.set('level', level)
    if (category) p.set('category', category)
    if (q.trim()) p.set('q', q.trim())
    return api<{ capacity: number; entries: Entry[] }>(`/api/admin/logs?${p}`)
      .then((r) => { setEntries(r.entries); setCapacity(r.capacity); setError(null) })
      .catch((e) => setError(e instanceof Error ? e.message : 'Could not load logs.'))
  }, [level, category, q])

  useEffect(() => { const t = setTimeout(() => void load(), 200); return () => clearTimeout(t) }, [load])
  useEffect(() => {
    if (!live) return
    const t = setInterval(() => { if (document.visibilityState === 'visible') void load() }, 10_000)
    return () => clearInterval(t)
  }, [live, load])

  return (
    <div className="admin__panel logs">
      <div className="row">
        <h1 className="grow">📋 Logs</h1>
        <label className="row logs__live"><input type="checkbox" checked={live} onChange={(e) => setLive(e.target.checked)} /> Live</label>
        <button className="key key--ghost key--small" onClick={() => void load()}>Refresh</button>
      </div>
      <p className="muted small">
        The last {capacity || 1000} warnings, errors, admin actions, party events and phone reports since the server started.
        For older entries, run <code>docker compose logs app</code> on the server.
      </p>

      <div className="chips logs__cats" role="group" aria-label="Category">
        {CATEGORIES.map(([id, label]) => (
          <button key={id} type="button" className={`chip${category === id ? ' is-on' : ''}`} aria-pressed={category === id} onClick={() => setCategory(id)}>{label}</button>
        ))}
      </div>
      <div className="row admin__tools">
        <input className="input admin__search" type="search" placeholder="Search…" aria-label="Search logs" value={q} onChange={(e) => setQ(e.target.value)} />
        <select className="input admin__select" aria-label="Level" value={level} onChange={(e) => setLevel(e.target.value)}>
          {LEVELS.map(([id, label]) => <option key={id} value={id}>{label}</option>)}
        </select>
      </div>

      {error && <p className="error" role="alert">{error}</p>}
      {entries && entries.length === 0 && <p className="muted">Nothing here yet. 🎉</p>}
      <ol className="logs__list">
        {entries?.map((e, i) => (
          <li key={`${e.time}-${i}`} className={`logs__item logs__item--${e.level.toLowerCase()}`}>
            <div className="logs__meta">
              <span aria-label={e.level}>{ICON[e.level] ?? '·'}</span>
              <time dateTime={e.time}>{new Date(e.time).toLocaleString(undefined, { month: 'short', day: 'numeric', hour: 'numeric', minute: '2-digit', second: '2-digit' })}</time>
              <span className="logs__cat">{e.category}</span>
            </div>
            {/* The server flattens line breaks to ⏎ so nothing can forge a log line; show them as lines here. */}
            <p className="logs__msg">{e.message.replaceAll(' ⏎ ', '\n')}</p>
            {e.exception && (
              <details className="logs__ex">
                <summary>Details</summary>
                <pre>{e.exception}</pre>
              </details>
            )}
          </li>
        ))}
      </ol>
    </div>
  )
}
