import { useState } from 'react'
import { Avatar } from '../components/Avatar'
import type { Who } from '../lib/types'
import { Counter, Verdict, pts } from './shared'
import type { GameUi, HostGameProps, PlayerGameProps } from './types'

/** 0 (hate it) … 10 (love it), as a face. */
const FACES = ['😖', '😖', '😕', '😕', '😐', '😐', '😐', '🙂', '🙂', '😍', '😍']
const face = (n: number) => FACES[Math.max(0, Math.min(10, Math.round(n)))]
const fmt = (n: number) => n.toLocaleString(undefined, { maximumFractionDigits: 1 })

interface Res { player: Who; rating: number; prediction: number; error: number; points: number; closest: boolean }

/** The 0–10 scale with everyone's rating on it, and the room's average. */
function Scale({ results, average }: { results: Res[]; average: number }) {
  // Players with the same rating stack upwards; the track is as tall as the tallest stack.
  const levels = new Map<number, number>()
  const placed = results.map((r) => { const level = levels.get(r.rating) ?? 0; levels.set(r.rating, level + 1); return { r, level } })
  const tallest = Math.max(1, ...levels.values())
  return (
    <div className="hottake__scale" role="img" aria-label={`Room average ${fmt(average)} out of 10`}>
      <span className="hottake__end" aria-hidden="true">😖</span>
      <div className="hottake__track" style={{ height: `${1.2 + tallest * 2.5}em` }}>
        <span className="hottake__avgline" style={{ left: `${average * 10}%` }} aria-hidden="true" />
        {placed.map(({ r, level }) => (
          <span key={r.player.id} className="hottake__dot" style={{ left: `${r.rating * 10}%`, bottom: `${0.9 + level * 2.5}em`, animationDelay: `${level * 80}ms` }}>
            <Avatar id={r.player.avatar} size={40} />
          </span>
        ))}
        <span className="hottake__avg" style={{ left: `${average * 10}%` }}><strong>{fmt(average)}</strong><small>average</small></span>
      </div>
      <span className="hottake__end" aria-hidden="true">😍</span>
    </div>
  )
}

function Host({ view, round }: HostGameProps) {
  if (!round?.prompt) return null
  const results: Res[] = round.results ?? []
  const revealing = view.phase === 'reveal'
  return (
    <div className="stagecol hottake">
      <Counter index={round.index} total={round.total} label="Take" />
      <div className={`tag prompt-tag hottake__prompt${revealing ? ' prompt-tag--compact' : ''}`}>{round.prompt}</div>
      {!revealing && (
        <>
          <p className="hottake__faces" aria-hidden="true">😖 😕 😐 🙂 😍</p>
          <p className="counter">Rate it, then guess the room's average. <strong>{round.answered.length}</strong> of {view.players.filter((p) => p.connected).length} in</p>
        </>
      )}
      {revealing && round.average != null && (
        <>
          <Scale results={results} average={round.average} />
          {round.hottest && <p className="hottake__hottest">🌶️ Hottest take: <strong>{round.hottest.name}</strong></p>}
          {round.note && <p className="note">{round.note}</p>}
          <ol className="estimates">
            {results.map((r) => (
              <li key={r.player.id} className={r.closest ? 'estimates--win' : ''}>
                <Avatar id={r.player.avatar} size={40} />
                <span className="grow">{r.player.name}</span>
                <span className="estimates__guess">guessed {fmt(r.prediction)}</span>
                <span className="estimates__pts">{r.points > 0 ? pts(r.points) : ''}</span>
              </li>
            ))}
          </ol>
        </>
      )}
      {revealing && round.average == null && <p className="muted">No takes this time!</p>}
    </div>
  )
}

function Player({ view, round, act }: PlayerGameProps) {
  return <Rater key={round?.index ?? -1} view={view} round={round} act={act} />
}

function Rater({ view, round, act }: PlayerGameProps) {
  const [rating, setRating] = useState<number>(round?.myRating ?? 5)
  const [prediction, setPrediction] = useState<number>(round?.myPrediction ?? 5)
  if (!round?.prompt) return null
  if (view.phase === 'reveal') {
    if (round.myRating == null) return <Verdict good={false}>No take this time</Verdict>
    return (
      <div className="stack center">
        <Verdict good={round.points > 0}>{round.closest ? 'Closest guess! 🎯' : round.points >= 300 ? 'You read the room!' : round.points > 0 ? 'Not bad!' : 'Way off!'}</Verdict>
        {round.points > 0 && <p className="phone__score">{pts(round.points)}</p>}
        <p className="muted">Room average <strong>{fmt(round.average)}</strong> · you guessed {fmt(round.myPrediction)} · you said {face(round.myRating)}</p>
      </div>
    )
  }
  const locked = round.myRating != null
  return (
    <form className="stack hottake-phone" onSubmit={(e) => { e.preventDefault(); act('take', { rating, prediction }) }}>
      <p className="phone-prompt">{round.prompt}</p>
      <label className="hottake-phone__row">
        <span className="hottake-phone__label">Your take <span className="hottake-phone__face" aria-hidden="true">{face(rating)}</span></span>
        <input type="range" className="hottake-phone__slider" min={0} max={10} step={1} value={rating} onChange={(e) => setRating(Number(e.target.value))} aria-valuetext={`${rating} out of 10`} />
        <span className="hottake-phone__ends" aria-hidden="true"><span>😖 hate it</span><span>love it 😍</span></span>
      </label>
      <label className="hottake-phone__row">
        <span className="hottake-phone__label">Room's average? <strong className="hottake-phone__num">{fmt(prediction)}</strong></span>
        <input type="range" className="hottake-phone__slider" min={0} max={10} step={0.5} value={prediction} onChange={(e) => setPrediction(Number(e.target.value))} aria-valuetext={`${fmt(prediction)} out of 10`} />
      </label>
      {locked && <p className="hottake-phone__locked" role="status">✅ Locked in: {face(round.myRating)} and {fmt(round.myPrediction)}. You can change it until time's up.</p>}
      <button className="key key--gilt key--block">{locked ? 'Change my take' : 'Lock it in'}</button>
    </form>
  )
}

export const HotTake: GameUi = { Host, Player, music: 0.4 }
