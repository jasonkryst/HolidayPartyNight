import { useEffect, useState } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { Avatar } from '../components/Avatar'
import { Backdrop } from '../components/Backdrop'
import { SiteFooter } from '../components/SiteFooter'
import { api } from '../lib/api'
import { useTodayEdition, wordsOf } from '../lib/edition'

interface Hof {
  recent: { id: string; roomCode: string; endedAt: string; occasion?: string | null; players: { name: string; avatar: string; score: number; rank: number | null }[] }[]
  best: { name: string; avatar: string; score: number; endedAt: string }[]
  champions: { name: string; wins: number }[]
  legends?: { name: string; avatar: string; parties: number; wins: number; points: number }[]
  /** Editions that have finished parties, for the filter. */
  editions?: { id: string; name: string; emoji: string; parties: number }[]
}

export function HallOfFame() {
  const [data, setData] = useState<Hof | null>(null)
  const [error, setError] = useState<string | null>(null)
  const w = wordsOf(useTodayEdition())
  const [params, setParams] = useSearchParams()
  const edition = params.get('edition') ?? ''
  useEffect(() => {
    let live = true
    const q = edition ? `?edition=${encodeURIComponent(edition)}` : ''
    api<Hof>(`/api/hall-of-fame${q}`).then((d) => { if (live) setData(d) }).catch((e) => { if (live) setError(e.message) })
    return () => { live = false }
  }, [edition])
  const editions = data?.editions ?? []
  const pick = (id: string) => setParams(id ? { edition: id } : {}, { replace: true })
  return (
    <div className="hof">
      <Backdrop density={0.4} />
      <main className="hof__main">
        <Link to="/">Back to the party</Link>
        <h1>Hall of Fame</h1>
        {editions.length > 1 && (
          <div className="hof__filter" role="group" aria-label="Show parties from">
            <button type="button" className="chip" aria-pressed={!edition} onClick={() => pick('')}>All</button>
            {editions.map((e) => (
              <button key={e.id} type="button" className="chip" aria-pressed={edition === e.id} onClick={() => pick(e.id)}>
                {e.emoji} {e.name} <small className="muted">{e.parties}</small>
              </button>
            ))}
          </div>
        )}
        {error && <p className="error">{error}</p>}
        {data && data.recent.length === 0 && <p className="muted">No finished parties yet. Go make some memories!</p>}
        {data && data.recent.length > 0 && (
          <div className="hof__grid">
            <section className="hof__panel">
              <h2>Most wins</h2>
              <ol className="hof__list">
                {data.champions.map((c) => <li key={c.name}><span className="grow">{c.name}</span><strong>{c.wins} {c.wins === 1 ? 'win' : 'wins'}</strong></li>)}
              </ol>
            </section>
            {!!data.legends?.length && (
              <section className="hof__panel">
                <h2>{w('legends')}</h2>
                <p className="muted hof__note">Same phone, every party.</p>
                <ol className="hof__list">
                  {data.legends.map((l) => (
                    <li key={`${l.name}-${l.avatar}`}>
                      <Avatar id={l.avatar} size={32} />
                      <span className="grow">{l.name}<small className="muted"> · {l.parties} {l.parties === 1 ? 'party' : 'parties'}</small></span>
                      <strong>{l.wins} {l.wins === 1 ? 'win' : 'wins'}</strong>
                    </li>
                  ))}
                </ol>
              </section>
            )}
            <section className="hof__panel">
              <h2>Highest scores</h2>
              <ol className="hof__list">
                {data.best.map((b, i) => <li key={i}><Avatar id={b.avatar} size={32} /><span className="grow">{b.name}</span><strong>{b.score.toLocaleString()}</strong></li>)}
              </ol>
            </section>
            <section className="hof__panel">
              <h2>Recent parties</h2>
              {data.recent.map((g) => (
                <div key={g.id} className="hof__game">
                  <span className="muted">{new Date(g.endedAt).toLocaleString([], { dateStyle: 'medium', timeStyle: 'short' })}{g.occasion && ` · ${g.occasion}`}</span>
                  <span>🏆 <strong>{g.players[0]?.name}</strong> with {g.players[0]?.score.toLocaleString()} points, against {g.players.length - 1} {g.players.length === 2 ? 'other' : 'others'}</span>
                </div>
              ))}
            </section>
          </div>
        )}
      </main>
      <SiteFooter><Link to="/">Home</Link></SiteFooter>
    </div>
  )
}
