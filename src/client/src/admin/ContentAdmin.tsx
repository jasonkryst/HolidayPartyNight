import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { api } from '../lib/api'
import type { GameInfo } from '../lib/types'
import { CONTENT_FIELDS } from './contentFields'
import { TvPreviewFrame } from './TvPreviewFrame'

interface Entry {
  id: string
  gameType: string
  prompt: string
  answer: string | null
  alternates: string[]
  note: string | null
  tags: string[]
  /** Empty = every edition. */
  editions: string[]
  enabled: boolean
  source: string
  updatedAt: string
}
interface Version { edition: string; name: string; icon: string; inLineup: boolean }
interface Summary {
  game: GameInfo
  /** What the game is in any edition ("Trivia quiz"). */
  kind: { name: string; icon: string }
  /** Its name in each edition (Reindeer Quiz, Quick Quiz…): one game, one pool of questions. */
  versions: Version[]
  ticker: boolean
  total: number; enabled: number; byEdition: Record<string, number>
}

const EDITION_KEY = 'np.admin.edition'

/** The game as this edition calls it, or its neutral name for "All editions". */
const nameIn = (s: Summary, edition: string) => {
  const v = edition ? s.versions.find((x) => x.edition === edition) : undefined
  return v ? { icon: v.icon, name: v.name } : s.kind
}

/** Games grouped for the picker: the edition's line-up, its other games, then the TV ticker. */
function groups(summary: Summary[], edition: string): { label: string; items: Summary[] }[] {
  const games = summary.filter((s) => !s.ticker)
  const ticker = summary.filter((s) => s.ticker)
  const inLineup = (s: Summary) => !!s.versions.find((v) => v.edition === edition)?.inLineup
  const out = edition
    ? [{ label: 'In this edition', items: games.filter(inLineup) }, { label: 'Other games', items: games.filter((s) => !inLineup(s)) }]
    : [{ label: 'Games', items: games }]
  return [...out, { label: 'TV ticker', items: ticker }].filter((g) => g.items.length > 0)
}
interface OccasionRef { tag: string; label: string; emoji: string }
interface EditionRef { id: string; label: string; emoji: string; occasions?: OccasionRef[] }

/** Occasion tags ("occasion:birthday") have their own checkboxes, apart from the free-text tags. */
const isOccasion = (tag: string) => tag.startsWith('occasion:')

const empty = (gameType: string, editions: string[] = []) => ({ gameType, prompt: '', answer: '', alternates: '', note: '', tags: '', occasions: [] as string[], editions, enabled: true })
type Draft = ReturnType<typeof empty> & { id?: string }

const toDraft = (e: Entry): Draft => ({
  id: e.id, gameType: e.gameType, prompt: e.prompt, answer: e.answer ?? '',
  alternates: e.alternates.join('\n'), note: e.note ?? '', tags: e.tags.filter((t) => !isOccasion(t)).join(', '), occasions: e.tags.filter(isOccasion), editions: e.editions ?? [], enabled: e.enabled,
})
const fromDraft = (d: Draft) => ({
  gameType: d.gameType, prompt: d.prompt, answer: d.answer || null,
  alternates: d.alternates.split('\n').map((s) => s.trim()).filter(Boolean),
  note: d.note || null,
  tags: [...d.tags.split(',').map((s) => s.trim()).filter(Boolean), ...d.occasions],
  editions: d.editions,
  enabled: d.enabled,
})

export function ContentAdmin() {
  const [summary, setSummary] = useState<Summary[]>([])
  const [game, setGame] = useState<string>('')
  const [items, setItems] = useState<Entry[]>([])
  const [q, setQ] = useState('')
  const [draft, setDraft] = useState<Draft | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [flash, setFlash] = useState<string | null>(null)
  const [editions, setEditions] = useState<EditionRef[]>([])
  // Edition first: it decides what the games are called. Defaults to today's edition; "" = all editions.
  const [edition, setEditionState] = useState(() => localStorage.getItem(EDITION_KEY) ?? '')
  const setEdition = (id: string) => { setEditionState(id); localStorage.setItem(EDITION_KEY, id) }
  useEffect(() => {
    api<{ editions: EditionRef[]; now: { edition: string } }>('/api/admin/editions').then((r) => {
      setEditions(r.editions)
      const saved = localStorage.getItem(EDITION_KEY)
      if (saved === null || (saved && !r.editions.some((e) => e.id === saved))) setEditionState(r.now.edition)
    }).catch(() => {})
  }, [])
  const editionName = (id: string) => { const e = editions.find((x) => x.id === id); return e ? `${e.emoji} ${e.label}` : id }

  const loadSummary = useCallback(() => api<Summary[]>('/api/admin/content/summary').then((s) => { setSummary(s); setGame((g) => g || s[0]?.game.id || '') }), [])
  const loadItems = useCallback(() => {
    if (!game) return
    const params = new URLSearchParams({ gameType: game })
    if (q.trim()) params.set('q', q.trim())
    if (edition) params.set('edition', edition)
    return api<Entry[]>(`/api/admin/content?${params}`).then(setItems)
  }, [game, q, edition])

  useEffect(() => { void loadSummary() }, [loadSummary])
  useEffect(() => { const t = setTimeout(() => void loadItems(), 200); return () => clearTimeout(t) }, [loadItems])

  const spec = CONTENT_FIELDS[game] ?? CONTENT_FIELDS['merry-minds']
  const info = useMemo(() => summary.find((s) => s.game.id === game), [summary, game])
  /** The occasions of the editions this draft is for (an item for every edition can use any of them). */
  const occasionsFor = (d: Draft) => (info?.ticker ? [] : editions.filter((e) => d.editions.length === 0 || d.editions.includes(e.id)).flatMap((e) => e.occasions ?? []))
  const occasionName = (tag: string) => { const o = editions.flatMap((e) => e.occasions ?? []).find((x) => x.tag === tag); return o ? `${o.emoji} ${o.label}` : tag }
  const shown = info ? nameIn(info, edition) : null
  const picker = useMemo(() => groups(summary, edition), [summary, edition])
  const countOf = (s: Summary) => (edition ? s.byEdition?.[edition] ?? 0 : `${s.enabled}/${s.total}`)
  /** The other names this game goes by, e.g. "Trivia quiz · 🎄 Reindeer Quiz · 🎉 Quick Quiz". */
  const aka = info ? [info.kind.name, ...[...new Map(info.versions.map((v) => [v.name, v])).values()].map((v) => `${editions.find((e) => e.id === v.edition)?.emoji ?? ''} ${v.name}`.trim())] : []

  const refresh = async (msg: string) => { setFlash(msg); setTimeout(() => setFlash(null), 2500); await Promise.all([loadItems(), loadSummary()]) }

  const save = async () => {
    if (!draft) return
    setError(null)
    try {
      if (draft.id) await api(`/api/admin/content/${draft.id}`, { method: 'PUT', json: fromDraft(draft) })
      else await api('/api/admin/content', { method: 'POST', json: fromDraft(draft) })
      setDraft(null)
      await refresh('Saved.')
    } catch (e) { setError(e instanceof Error ? e.message : 'Save failed.') }
  }

  // Flip in place (the list is sorted by last change, so reloading would make the row jump to the top).
  const toggle = async (e: Entry) => {
    const flip = (on: boolean) => setItems((xs) => xs.map((x) => (x.id === e.id ? { ...x, enabled: on } : x)))
    flip(!e.enabled)
    try {
      await api(`/api/admin/content/${e.id}`, { method: 'PUT', json: { ...fromDraft(toDraft(e)), enabled: !e.enabled } })
      void loadSummary()
    } catch (err) {
      flip(e.enabled)
      setError(err instanceof Error ? err.message : 'Could not change that item.')
    }
  }

  const remove = async (id: string, prompt: string) => {
    if (!confirm(`Delete "${prompt}"? This can't be undone (you can turn it off instead).`)) return
    await api(`/api/admin/content/${id}`, { method: 'DELETE' })
    setDraft(null)
    await refresh('Deleted.')
  }

  // The questions scroll in their own panel: another game starts at the top.
  const panelRef = useRef<HTMLElement>(null)
  useEffect(() => { panelRef.current?.scrollTo(0, 0) }, [game, edition])

  const formRef = useRef<HTMLFormElement>(null)
  const openDraft = (d: Draft) => { setDraft(d); requestAnimationFrame(() => formRef.current?.scrollIntoView({ behavior: 'smooth', block: 'start' })) }
  const onCount = items.filter((e) => e.enabled).length

  const exportJson = async () => {
    const data = await api<unknown[]>(`/api/admin/content/export?gameType=${encodeURIComponent(game)}`)
    const blob = new Blob([JSON.stringify(data, null, 2)], { type: 'application/json' })
    const a = document.createElement('a')
    a.href = URL.createObjectURL(blob)
    a.download = `${game}.json`
    a.click()
    URL.revokeObjectURL(a.href)
  }

  const importJson = async (file: File) => {
    setError(null)
    try {
      const items = JSON.parse(await file.text())
      if (!Array.isArray(items)) throw new Error('The file should contain a JSON array of items.')
      const replace = confirm(`Import ${items.length} items into ${shown?.name}.\n\nOK = replace ALL existing ${shown?.name} content\nCancel = add to existing content`)
      const r = await api<{ imported: number }>('/api/admin/content/import', { method: 'POST', json: { gameType: game, items, replaceExisting: replace } })
      await refresh(`Imported ${r.imported} items.`)
    } catch (e) { setError(e instanceof Error ? e.message : 'Import failed.') }
  }

  function editionPicker(className: string) {
    if (editions.length < 2) return null
    return (
      <label className={`admin__editionpick ${className}`}>
        <span className="visually-hidden">Edition</span>
        <select className="input" aria-label="Edition" value={edition} onChange={(e) => setEdition(e.target.value)}>
          {editions.map((ed) => <option key={ed.id} value={ed.id}>{ed.emoji} {ed.label}</option>)}
          <option value="">🌐 All editions</option>
        </select>
      </label>
    )
  }

  return (
    <div className="admin__split">
      <aside className="admin__games" aria-label="Games">
        {editionPicker('admin__edition-side')}
        {picker.map((g) => (
          <div key={g.label} className="admin__gamegroup" role="group" aria-label={g.label}>
            <h2 className="admin__grouphead">{g.label}</h2>
            {g.items.map((s) => {
              const n = nameIn(s, edition)
              return (
                <button key={s.game.id} className={`admin__game${s.game.id === game ? ' is-on' : ''}`} onClick={() => { setGame(s.game.id); setDraft(null) }}>
                  <span aria-hidden="true">{n.icon}</span>
                  <span className="grow">{n.name}</span>
                  <small title={edition ? `Enabled items ${editionName(edition)} can use` : 'Enabled / total'}>{countOf(s)}</small>
                </button>
              )
            })}
          </div>
        ))}
      </aside>

      <section className="admin__panel" ref={panelRef}>
        <div className="row">
          <div className="grow admin__titlewrap">
            <h1>{shown?.icon} {shown?.name}</h1>
            {!info?.ticker && aka.length > 1 && <p className="muted small admin__aka">One game, one pool of questions: {aka.join(' · ')}</p>}
          </div>
          <div className="admin__gamepick">
            {editionPicker('admin__edition-top')}
            <select className="input" aria-label="Game" value={game} onChange={(e) => { setGame(e.target.value); setDraft(null) }}>
              {picker.map((g) => (
                <optgroup key={g.label} label={g.label}>
                  {g.items.map((s) => { const n = nameIn(s, edition); return <option key={s.game.id} value={s.game.id}>{n.icon} {n.name} ({countOf(s)})</option> })}
                </optgroup>
              ))}
            </select>
          </div>
          {game !== 'snowball-showdown' && <button className="key key--gilt key--small" onClick={() => openDraft(empty(game, edition ? [edition] : []))}>+ Add</button>}
        </div>
        {game === 'snowball-showdown' && <p className="muted">Snowball Showdown doesn't use any questions — nothing to edit here.</p>}
        {flash && <p className="admin__flash" role="status">{flash}</p>}
        {error && <p className="error" role="alert">{error}</p>}

        {draft && (
          <form ref={formRef} className="admin__form" onSubmit={(e) => { e.preventDefault(); void save() }}>
            <h2>{draft.id ? 'Edit item' : 'New item'}</h2>
            <Field spec={spec.prompt} value={draft.prompt} onChange={(v) => setDraft({ ...draft, prompt: v })} multiline />
            {spec.answer && <Field spec={spec.answer} value={draft.answer} onChange={(v) => setDraft({ ...draft, answer: v })} />}
            {spec.alternates && <Field spec={spec.alternates} value={draft.alternates} onChange={(v) => setDraft({ ...draft, alternates: v })} multiline />}
            {spec.note && <Field spec={spec.note} value={draft.note} onChange={(v) => setDraft({ ...draft, note: v })} multiline />}
            {spec.tags && <Field spec={spec.tags} value={draft.tags} onChange={(v) => setDraft({ ...draft, tags: v })} />}
            {editions.length > 1 && (
              <fieldset className="admin__editions">
                <legend>Which editions use it?</legend>
                <label><input type="checkbox" checked={draft.editions.length === 0} onChange={(e) => setDraft({ ...draft, editions: e.target.checked ? [] : [editions[0].id] })} /> Every edition</label>
                {editions.map((ed) => (
                  <label key={ed.id}>
                    <input
                      type="checkbox" disabled={draft.editions.length === 0} checked={draft.editions.length === 0 || draft.editions.includes(ed.id)}
                      onChange={(e) => {
                        const next = e.target.checked ? [...draft.editions, ed.id] : draft.editions.filter((x) => x !== ed.id)
                        if (next.length > 0) setDraft({ ...draft, editions: next })
                      }}
                    /> {ed.emoji} {ed.label}
                  </label>
                ))}
                <small className="muted">Keep holiday-specific items to their edition; neutral ones can go everywhere.</small>
              </fieldset>
            )}
            {occasionsFor(draft).length > 0 && (
              <fieldset className="admin__editions">
                <legend>Only for an occasion?</legend>
                {occasionsFor(draft).map((o) => (
                  <label key={o.tag}>
                    <input
                      type="checkbox" checked={draft.occasions.includes(o.tag)}
                      onChange={(e) => setDraft({ ...draft, occasions: e.target.checked ? [...draft.occasions, o.tag] : draft.occasions.filter((x) => x !== o.tag) })}
                    /> {o.emoji} {o.label}
                  </label>
                ))}
                <small className="muted">None ticked: any party can use it. Ticked: only those occasions do, and they use it first.</small>
              </fieldset>
            )}
            {info && <TvPreviewFrame game={info.game} draft={draft} />}
            <label className="row"><input type="checkbox" checked={draft.enabled} onChange={(e) => setDraft({ ...draft, enabled: e.target.checked })} /> Use this in games</label>
            <div className="row">
              <button className="key key--gilt key--small">Save</button>
              <button type="button" className="key key--ghost key--small" onClick={() => setDraft(null)}>Cancel</button>
              {draft.id && <button type="button" className="key key--ghost key--small admin__danger" onClick={() => void remove(draft.id!, draft.prompt)}>Delete</button>}
            </div>
          </form>
        )}

        {game !== 'snowball-showdown' && (
          <>
            <div className="row admin__tools">
              <input className="input admin__search" type="search" placeholder="Search…" aria-label="Search questions" value={q} onChange={(e) => setQ(e.target.value)} />
              <details className="admin__more">
                <summary className="key key--ghost key--small">More ▾</summary>
                <div className="admin__menu">
                  <button className="key key--ghost key--small key--block" onClick={exportJson}>Export JSON</button>
                  <label className="key key--ghost key--small key--block">
                    Import JSON
                    <input type="file" accept="application/json,.json" hidden onChange={(e) => { const f = e.target.files?.[0]; if (f) void importJson(f); e.target.value = '' }} />
                  </label>
                  <button className="key key--ghost key--small key--block" onClick={async () => { const r = await api<{ added: number }>(`/api/admin/content/restore/${game}`, { method: 'POST' }); await refresh(`Restored ${r.added} starter items.`) }}>Restore starter items</button>
                </div>
              </details>
            </div>
            <p className="muted small admin__count">{items.length} {items.length === 1 ? 'item' : 'items'}{q.trim() || edition ? ' match' : ''} · {onCount} on</p>
            <table className="admin__table admin__table--content">
              <thead><tr><th>{spec.prompt.label}</th>{spec.answer && <th>{spec.answer.label}</th>}<th>In games</th><th><span className="visually-hidden">Edit</span></th></tr></thead>
              <tbody>
                {items.map((e) => (
                  <tr key={e.id} className={e.enabled ? '' : 'is-off'}>
                    <td className="admin__prompt" onClick={() => openDraft(toDraft(e))}>
                      {e.prompt}
                      {e.tags.length > 0 && <small className="admin__tags">{e.tags.map((t) => (isOccasion(t) ? occasionName(t) : t)).join(', ')}</small>}
                      {editions.length > 1 && <small className="admin__edtags">{(e.editions ?? []).length === 0 ? 'Every edition' : e.editions.map(editionName).join(' · ')}</small>}
                    </td>
                    {spec.answer && <td className="admin__answer">{e.answer}</td>}
                    <td className="admin__status">
                      <button type="button" role="switch" aria-checked={e.enabled} aria-label={`Use "${e.prompt}" in games`} className="switch" onClick={() => void toggle(e)}>
                        <span className="switch__knob" />
                      </button>
                    </td>
                    <td className="admin__actions">
                      <button className="key key--ghost key--small" onClick={() => openDraft(toDraft(e))}>Edit</button>
                    </td>
                  </tr>
                ))}
                {items.length === 0 && <tr><td colSpan={4} className="muted">No items yet. Games fall back to the built-in starter set until you add some.</td></tr>}
              </tbody>
            </table>
          </>
        )}
      </section>
    </div>
  )
}

function Field({ spec, value, onChange, multiline }: { spec: { label: string; help?: string }; value: string; onChange: (v: string) => void; multiline?: boolean }) {
  const id = `f-${spec.label.replace(/\W+/g, '-')}`
  return (
    <div className="field">
      <label htmlFor={id}>{spec.label}</label>
      {multiline
        ? <textarea id={id} className="input" rows={3} value={value} onChange={(e) => onChange(e.target.value)} />
        : <input id={id} className="input" value={value} onChange={(e) => onChange(e.target.value)} />}
      {spec.help && <small className="muted">{spec.help}</small>}
    </div>
  )
}
