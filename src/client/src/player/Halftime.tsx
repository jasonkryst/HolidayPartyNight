import { useState } from 'react'
import { useWords } from '../lib/edition'
import type { PlayerView, Predictions } from '../lib/types'

type Command = (cmd: string, data?: unknown) => Promise<string | null | undefined>

/** Runs a command and shows its problem next to the form that sent it. */
function useSend(command: Command) {
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  const send = async (cmd: string, data?: unknown) => {
    setBusy(true)
    const reply = await command(cmd, data)
    setBusy(false)
    setError(reply === undefined ? 'This phone lost its connection. Try again in a moment.' : reply)
    return reply === null
  }
  return { send, busy, problem: error && <p className="error" role="alert">{error}</p> }
}

/** A phone while the party is paused. */
export function Paused({ view, command }: { view: PlayerView; command: Command }) {
  const w = useWords()
  return (
    <section className="stack center">
      <div className="phone__bigicon" aria-hidden="true">{view.occasion?.emoji ?? '☕'}</div>
      <h1>{view.paused?.title}</h1>
      <p className="muted">{view.you.isHeadElf ? 'Tap Resume when everyone is back. Nothing is lost.' : `The ${w('host')} will start again soon. Nothing is lost.`}</p>
      {view.canPredict && <OpenForm command={command} />}
      <Halftime view={view} command={command} />
    </section>
  )
}

/** The halftime predictions, as this phone sees them: make one, wait, or (host) enter the final score. */
export function Halftime({ view, command }: { view: PlayerView; command: Command }) {
  const p = view.predictions
  if (!p) return null
  const mine = p.mine && <p>You said <strong>{p.first} {p.mine[0]} – {p.mine[1]} {p.second}</strong></p>
  if (p.final) {
    const points = p.picks?.find((x) => x.player.id === view.you.id)?.points ?? 0
    return <div className="halftime"><p>🏁 Final score: <strong>{p.first} {p.final[0]} – {p.final[1]} {p.second}</strong></p>{mine}{points > 0 && <p className="phone__score">+{points}</p>}</div>
  }
  return (
    <div className="halftime">
      {p.open && <PredictForm p={p} command={command} />}
      {!p.open && mine}
      {view.you.isHeadElf ? <HostTools p={p} command={command} /> : !p.open && <p className="muted small">Points at the final whistle. 🏁</p>}
    </div>
  )
}

function OpenForm({ command }: { command: Command }) {
  const [first, setFirst] = useState('')
  const [second, setSecond] = useState('')
  const { send, busy, problem } = useSend(command)
  return (
    <form className="halftime" onSubmit={(e) => { e.preventDefault(); void send('openPredictions', { first, second }) }}>
      <p><strong>🔮 Halftime?</strong> Have everyone predict the final score.</p>
      {problem}
      <div className="halftime__scores">
        <input className="input" aria-label="First team" placeholder="Team 1" maxLength={16} autoComplete="off" value={first} onChange={(e) => setFirst(e.target.value)} />
        <input className="input" aria-label="Second team" placeholder="Team 2" maxLength={16} autoComplete="off" value={second} onChange={(e) => setSecond(e.target.value)} />
      </div>
      <button className="key key--kraft key--small" disabled={busy || !first.trim() || !second.trim()}>Start predictions</button>
    </form>
  )
}

/** Two scores and a button. */
function ScoreForm({ p, start, label, button, onSend, busy }: { p: Predictions; start?: number[] | null; label: string; button: string; onSend: (first: number, second: number) => void; busy: boolean }) {
  const [score, setScore] = useState([start?.[0]?.toString() ?? '', start?.[1]?.toString() ?? ''])
  const field = (i: 0 | 1, team: string) => (
    <label className="field">
      <span>{team}</span>
      <input className="input" aria-label={`${label}: ${team}`} inputMode="numeric" pattern="[0-9]*" maxLength={3} autoComplete="off" value={score[i]}
        onChange={(e) => { const v = e.target.value.replace(/\D/g, ''); setScore(i === 0 ? [v, score[1]] : [score[0], v]) }} />
    </label>
  )
  return (
    <form className="halftime__form" onSubmit={(e) => { e.preventDefault(); onSend(Number(score[0]), Number(score[1])) }}>
      <div className="halftime__scores">{field(0, p.first)}{field(1, p.second)}</div>
      <button className="key key--gilt key--small" disabled={busy || !score[0] || !score[1]}>{button}</button>
    </form>
  )
}

function PredictForm({ p, command }: { p: Predictions; command: Command }) {
  const { send, busy, problem } = useSend(command)
  return (
    <>
      <p><strong>🔮 What will the final score be?</strong></p>
      {problem}
      <ScoreForm p={p} start={p.mine} label="My prediction" button={p.mine ? 'Change my prediction' : 'Lock it in'} busy={busy} onSend={(first, second) => void send('predict', { first, second })} />
      {p.mine && <p className="muted small" role="status">You said {p.mine[0]}–{p.mine[1]}. You can change it until predictions close.</p>}
    </>
  )
}

function HostTools({ p, command }: { p: Predictions; command: Command }) {
  const { send, busy, problem } = useSend(command)
  const callOff = <button type="button" className="linkish" disabled={busy} onClick={() => { if (confirm('Call off the predictions? Nobody scores.')) void send('cancelPredictions') }}>Call off the predictions</button>
  if (p.open) {
    return (
      <>
        {problem}
        <button type="button" className="key key--kraft key--small" disabled={busy || p.count === 0} onClick={() => void send('lockPredictions')}>Close predictions ({p.count} in)</button>
        {callOff}
      </>
    )
  }
  return (
    <>
      <p className="muted small">At the final whistle, enter the real score:</p>
      {problem}
      <ScoreForm p={p} label="Final score" button="That's the final score" busy={busy} onSend={(first, second) => { if (confirm(`Final score: ${p.first} ${first}, ${p.second} ${second}?`)) void send('finalScore', { first, second }) }} />
      {callOff}
    </>
  )
}
