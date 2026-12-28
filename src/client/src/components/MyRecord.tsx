import { useEffect, useRef, useState } from 'react'
import { useWords } from '../lib/edition'
import { usePlayerRecord, type PlayerRecord } from '../lib/record'

/** "Your North Pole record": this phone's results across every finished party, with the whole story a tap away. */
export function MyRecord({ justFinished = false }: { justFinished?: boolean }) {
  const record = usePlayerRecord({ justFinished })
  const w = useWords()
  if (!record) return null
  return (
    <aside className="record" aria-label={w('recordTitle')}>
      <h2 className="record__title">{w('recordTitle')}</h2>
      <Totals r={record} />
      {record.bestGame && <p className="record__best">Your best game: {record.bestGame.icon} <strong>{record.bestGame.name}</strong> ({n(record.bestGame.average)} pts a game)</p>}
      <RecordButton record={record} />
    </aside>
  )
}

/** Just the way in, for places without room for the card. Nothing for a phone that hasn't finished a party. */
export function MyRecordLink() {
  const record = usePlayerRecord()
  return record && <RecordButton record={record} />
}

const n = (x: number) => x.toLocaleString()
const count = (x: number, one: string, many: string) => `${n(x)} ${x === 1 ? one : many}`
const MEDALS = ['🥇', '🥈', '🥉']
const place = (rank: number) => {
  const tens = rank % 100
  const end = tens >= 11 && tens <= 13 ? 'th' : ['th', 'st', 'nd', 'rd'][rank % 10] ?? 'th'
  return `${MEDALS[rank - 1] ? `${MEDALS[rank - 1]} ` : ''}${rank}${end}`
}
const day = (iso: string) => {
  const d = new Date(iso)
  return d.toLocaleDateString(undefined, { month: 'short', day: 'numeric', ...(d.getFullYear() !== new Date().getFullYear() ? { year: 'numeric' } : {}) })
}

function Totals({ r }: { r: PlayerRecord }) {
  return (
    <dl className="record__stats">
      <div><dt>Parties</dt><dd>{n(r.parties)}</dd></div>
      <div><dt>Wins</dt><dd>{n(r.wins)}</dd></div>
      <div><dt>Podiums</dt><dd>{n(r.podiums)}</dd></div>
      <div><dt>Best score</dt><dd>{n(r.bestScore)}</dd></div>
    </dl>
  )
}

/**
 * Opens over whatever is on screen, so nobody leaves their party to look. If the party moves on, the screen
 * underneath is replaced and this goes with it.
 */
function RecordButton({ record }: { record: PlayerRecord }) {
  const w = useWords()
  const [open, setOpen] = useState(false)
  const dialog = useRef<HTMLDialogElement>(null)
  useEffect(() => { if (open) dialog.current?.showModal() }, [open])
  return (
    <>
      <button type="button" className="key key--ghost key--small" onClick={() => setOpen(true)}>📇 See my record</button>
      {open && (
        <dialog ref={dialog} className="recordpage" aria-label={w('recordTitle')} onClose={() => setOpen(false)}>
          <header className="sheet__head">
            <h2>{w('recordTitle')}</h2>
            <button type="button" className="key key--ghost key--small" onClick={() => dialog.current?.close()}>Close</button>
          </header>
          <Totals r={record} />
          <p className="muted small">Won {Math.round((record.wins / record.parties) * 100)}% of parties, with {count(record.points, 'point', 'points')} in all.</p>
          <Section title="By game" empty={!record.games?.length} note={record.games?.some((g) => g.rank) ? 'Places are by average, among people you’ve partied with.' : undefined}>
            {record.games?.map((g) => (
              <li key={g.id}>
                <span className="recordpage__icon" aria-hidden="true">{g.icon}</span>
                <span className="recordpage__main"><strong>{g.name}</strong><small>{count(g.plays, 'play', 'plays')} · average {n(g.average)} · best {n(g.best)}</small></span>
                {g.rank && <span className="recordpage__place">{place(g.rank)} <small>of {g.of}</small></span>}
              </li>
            ))}
          </Section>
          <Section title="By theme" empty={!record.editions?.length}>
            {record.editions?.map((e) => (
              <li key={e.id}>
                <span className="recordpage__icon" aria-hidden="true">{e.emoji}</span>
                <span className="recordpage__main"><strong>{e.name}</strong><small>{count(e.parties, 'party', 'parties')} · {count(e.wins, 'win', 'wins')} · best {n(e.bestScore)}</small></span>
              </li>
            ))}
          </Section>
          <Section title="Recent parties" empty={!record.recent?.length}>
            {record.recent?.map((p, i) => (
              <li key={i}>
                <span className="recordpage__icon" aria-hidden="true">{p.emoji}</span>
                <span className="recordpage__main">
                  <strong>{p.endedAt ? day(p.endedAt) : p.edition}</strong>
                  <small>{n(p.score)} points{p.top && <> · best: {p.top.icon} {p.top.name}, {n(p.top.points)}</>}</small>
                </span>
                {p.rank && <span className="recordpage__place">{place(p.rank)}</span>}
              </li>
            ))}
          </Section>
        </dialog>
      )}
    </>
  )
}

function Section({ title, note, empty, children }: { title: string; note?: string; empty: boolean; children: React.ReactNode }) {
  if (empty) return null
  return (
    <section>
      <h3>{title}</h3>
      {note && <p className="muted small">{note}</p>}
      <ul className="recordpage__list">{children}</ul>
    </section>
  )
}
