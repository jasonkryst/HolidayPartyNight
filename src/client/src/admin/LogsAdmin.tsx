import { useCallback, useEffect, useRef, useState } from 'react'
import { api } from '../lib/api'

interface Entry { id: number; time: string; level: string; category: string; message: string; exception: string | null }
interface Retention { days: number; maxEntries: number }
interface Summary { count: number; exact: boolean; oldest: string | null; bytes: number; dropped: number; retention: Retention }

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
const DAY_CHOICES = [[0, 'Forever'], [7, '7 days'], [30, '30 days'], [90, '90 days'], [180, '6 months'], [365, '1 year'], [730, '2 years']] as const

const fmtTime = (t: string) => new Date(t).toLocaleString(undefined, { month: 'short', day: 'numeric', hour: 'numeric', minute: '2-digit', second: '2-digit' })
const fmtBytes = (b: number) => b < 1024 * 1024 ? `${Math.max(1, Math.round(b / 1024))} KB` : b < 1024 ** 3 ? `${(b / 1024 / 1024).toFixed(1)} MB` : `${(b / 1024 ** 3).toFixed(2)} GB`
/** A <input type="date"> value (local day) → ISO instant; "to" includes the whole day. */
const dayStart = (d: string) => new Date(`${d}T00:00:00`).toISOString()
const dayEnd = (d: string) => { const x = new Date(`${d}T00:00:00`); x.setDate(x.getDate() + 1); return x.toISOString() }

function describe(r: Retention) {
  if (!r.days && !r.maxEntries) return 'Keeping everything, forever.'
  const parts = [r.days ? `the last ${DAY_CHOICES.find(([d]) => d === r.days)?.[1] ?? `${r.days} days`}` : '', r.maxEntries ? `at most ${r.maxEntries.toLocaleString()} entries` : '']
  return `Keeping ${parts.filter(Boolean).join(', and ')}.`
}

/** Admin → Logs: stored warnings, errors, admin actions, party events and phone reports, with export and retention. */
export function LogsAdmin() {
  const [entries, setEntries] = useState<Entry[] | null>(null)
  const [more, setMore] = useState(false)
  const [summary, setSummary] = useState<Summary | null>(null)
  const [level, setLevel] = useState('')
  const [category, setCategory] = useState('')
  const [q, setQ] = useState('')
  const [from, setFrom] = useState('')
  const [to, setTo] = useState('')
  const [live, setLive] = useState(true)
  const [error, setError] = useState<string | null>(null)
  const pagedRef = useRef(false)

  const params = useCallback(() => {
    const p = new URLSearchParams()
    if (level) p.set('level', level)
    if (category) p.set('category', category)
    if (q.trim()) p.set('q', q.trim())
    if (from) p.set('from', dayStart(from))
    if (to) p.set('to', dayEnd(to))
    return p
  }, [level, category, q, from, to])

  const load = useCallback(() => {
    pagedRef.current = false
    return api<{ entries: Entry[]; more: boolean }>(`/api/admin/logs?${params()}`)
      .then((r) => { setEntries(r.entries); setMore(r.more); setError(null) })
      .catch((e) => setError(e instanceof Error ? e.message : 'Could not load logs.'))
  }, [params])

  const loadSummary = useCallback(() => api<Summary>('/api/admin/logs/summary').then(setSummary).catch(() => {}), [])

  const loadOlder = async () => {
    if (!entries?.length) return
    const p = params(); p.set('before', String(entries[entries.length - 1].id))
    try {
      const r = await api<{ entries: Entry[]; more: boolean }>(`/api/admin/logs?${p}`)
      pagedRef.current = true
      setEntries([...entries, ...r.entries]); setMore(r.more)
    } catch (e) { setError(e instanceof Error ? e.message : 'Could not load logs.') }
  }

  useEffect(() => { const t = setTimeout(() => void load(), 200); return () => clearTimeout(t) }, [load])
  useEffect(() => { void loadSummary() }, [loadSummary])
  useEffect(() => {
    if (!live) return
    // Don't yank the list back to page one while someone is reading older entries.
    const t = setInterval(() => { if (document.visibilityState === 'visible' && !pagedRef.current) { void load(); void loadSummary() } }, 10_000)
    return () => clearInterval(t)
  }, [live, load, loadSummary])

  const exportUrl = (format: 'csv' | 'jsonl') => { const p = params(); p.set('format', format); return `/api/admin/logs/export?${p}` }

  return (
    <div className="admin__panel logs">
      <div className="row">
        <h1 className="grow">📋 Logs</h1>
        <label className="row logs__live"><input type="checkbox" checked={live} onChange={(e) => setLive(e.target.checked)} /> Live</label>
        <button className="key key--ghost key--small" onClick={() => { void load(); void loadSummary() }}>Refresh</button>
      </div>
      {summary && (
        <p className="muted small">
          {summary.exact ? '' : 'about '}{summary.count.toLocaleString()} entries{summary.oldest ? ` since ${new Date(summary.oldest).toLocaleDateString()}` : ''} · {fmtBytes(summary.bytes)} · {describe(summary.retention)}
          {summary.dropped > 0 && <> · <strong>{summary.dropped.toLocaleString()} not saved</strong> (database was unavailable)</>}
        </p>
      )}

      {summary && <RetentionEditor key={`${summary.retention.days}:${summary.retention.maxEntries}`} saved={summary.retention} onSaved={() => void loadSummary()} />}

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
      <div className="row admin__tools logs__range">
        <label className="logs__date">From <input className="input" type="date" value={from} max={to || undefined} onChange={(e) => setFrom(e.target.value)} /></label>
        <label className="logs__date">To <input className="input" type="date" value={to} min={from || undefined} onChange={(e) => setTo(e.target.value)} /></label>
        {(from || to) && <button type="button" className="key key--ghost key--small" onClick={() => { setFrom(''); setTo('') }}>All dates</button>}
        <span className="logs__export">
          <span className="muted small">Export these:</span>
          <a className="key key--ghost key--small" href={exportUrl('csv')} download>⬇️ CSV</a>
          <a className="key key--ghost key--small" href={exportUrl('jsonl')} download>⬇️ JSON</a>
        </span>
      </div>

      {error && <p className="error" role="alert">{error}</p>}
      {entries && entries.length === 0 && <p className="muted">Nothing here yet. 🎉</p>}
      <ol className="logs__list">
        {entries?.map((e) => (
          <li key={e.id} className={`logs__item logs__item--${e.level.toLowerCase()}`}>
            <div className="logs__meta">
              <span aria-label={e.level}>{ICON[e.level] ?? '·'}</span>
              <time dateTime={e.time}>{fmtTime(e.time)}</time>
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
      {more && <button type="button" className="key key--ghost logs__more" onClick={() => void loadOlder()}>Load older</button>}
    </div>
  )
}

/** Remounted (via key) whenever the saved setting changes, so it always starts from the saved values. */
function RetentionEditor({ saved, onSaved }: { saved: Retention; onSaved: () => void }) {
  const [days, setDays] = useState(saved.days)
  const [cap, setCap] = useState(saved.maxEntries ? String(saved.maxEntries) : '')
  const [busy, setBusy] = useState(false)
  const [msg, setMsg] = useState<{ ok: boolean; text: string } | null>(null)

  const custom = !DAY_CHOICES.some(([d]) => d === days)
  const save = async () => {
    const maxEntries = cap.trim() ? Number(cap) : 0
    if (!Number.isInteger(maxEntries) || maxEntries < 0) { setMsg({ ok: false, text: 'Entries must be a whole number (or empty for no limit).' }); return }
    const was = saved
    const shrinking = (days > 0 && (was.days === 0 || days < was.days)) || (maxEntries > 0 && (was.maxEntries === 0 || maxEntries < was.maxEntries))
    if (shrinking && !window.confirm('Older log entries beyond the new limit will be deleted permanently within a minute. Export them first if you need them. Continue?')) return
    setBusy(true); setMsg(null)
    try {
      await api('/api/admin/logs/retention', { method: 'PUT', json: { days, maxEntries } })
      setMsg({ ok: true, text: 'Saved.' }); onSaved()
    } catch (e) { setMsg({ ok: false, text: e instanceof Error ? e.message : 'Could not save.' }) } finally { setBusy(false) }
  }

  return (
    <details className="logs__retention">
      <summary>🗄️ Retention: how much to keep</summary>
      <p className="muted small">Applies to the stored logs shown here and in exports. Old entries are removed hourly; the default keeps everything forever. The container log (<code>docker compose logs</code>) is separate: see the logging docs.</p>
      <div className="row admin__tools logs__range">
        <label className="logs__date">Keep for
          <select className="input admin__select" value={custom ? 'custom' : days} onChange={(e) => setDays(e.target.value === 'custom' ? 14 : Number(e.target.value))}>
            {DAY_CHOICES.map(([d, label]) => <option key={d} value={d}>{label}</option>)}
            <option value="custom">Custom…</option>
          </select>
        </label>
        {custom && <label className="logs__date">Days <input className="input logs__num" type="number" min={1} max={36500} value={days} onChange={(e) => setDays(Math.max(1, Math.floor(Number(e.target.value) || 1)))} /></label>}
        <label className="logs__date">At most (entries) <input className="input logs__num" type="number" min={1000} step={1000} placeholder="no limit" value={cap} onChange={(e) => setCap(e.target.value)} /></label>
        <button type="button" className="key key--gilt key--small" disabled={busy} onClick={() => void save()}>Save</button>
      </div>
      {msg && <p className={msg.ok ? 'muted small' : 'error'} role={msg.ok ? 'status' : 'alert'}>{msg.text}</p>}
    </details>
  )
}
