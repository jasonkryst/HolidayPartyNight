import { useState } from 'react'
import type { Who } from '../lib/types'
import { Counter, Faces, Verdict, Waiting, pts } from './shared'
import type { GameUi, HostGameProps, PlayerGameProps } from './types'

interface Res { player: Who; pick: number; predict: number; points: number; selfAware: boolean }

const SIDES = ['A', 'B']

function Host({ view, round }: HostGameProps) {
  if (!round?.options) return null
  const results: Res[] = round.results ?? []
  const revealing = view.phase === 'reveal'
  const total = results.length
  const callers = results.filter((r) => r.points > 0)
  return (
    <div className="stagecol wyr">
      <Counter index={round.index} total={round.total} label="Dilemma" />
      <p className="wyr__ask">Would you rather…</p>
      <div className="wyr__sides">
        {round.options.map((o: string, i: number) => {
          const pickers = results.filter((r) => r.pick === i)
          const pct = total ? Math.round((pickers.length / total) * 100) : 0
          const won = revealing && round.majority === i
          return (
            <div key={i} className={`wyr__side wyr__side--${i}${won ? ' wyr__side--won' : ''}${revealing && round.majority !== i && round.majority !== -1 ? ' wyr__side--lost' : ''}`}>
              <span className="wyr__letter" aria-hidden="true">{SIDES[i]}</span>
              <span className="wyr__text">{o}</span>
              {revealing && (
                <>
                  <span className="wyr__pct">{pct}%</span>
                  <Faces people={pickers.map((r) => r.player)} size={40} />
                </>
              )}
            </div>
          )
        })}
        <span className="wyr__or" aria-hidden="true">or</span>
      </div>
      {!revealing && <p className="counter">Pick yours, then guess the crowd. <strong>{round.answered.length}</strong> of {view.players.filter((p) => p.connected).length} in</p>}
      {revealing && (
        <div className="wyr__callers">
          {round.majority === -1 ? <p className="wyr__lead">Dead heat! Everyone scores.</p>
            : callers.length > 0 ? <><span className="wyr__lead">Called it:</span><Faces people={callers.map((r) => r.player)} size={44} /></>
            : <p className="wyr__lead">Nobody saw that coming!</p>}
          {results.some((r) => r.selfAware) && <p className="muted small">⭐ Knew they'd be outvoted: {pts(200)} bonus</p>}
          {round.note && <p className="note">{round.note}</p>}
        </div>
      )}
    </div>
  )
}

function Player({ view, round, act }: PlayerGameProps) {
  return <Chooser key={round?.index ?? -1} view={view} round={round} act={act} />
}

function Chooser({ view, round, act }: PlayerGameProps) {
  const [pick, setPick] = useState<number | null>(null)
  const [editing, setEditing] = useState(false)
  if (!round?.options) return null
  const options: string[] = round.options

  if (view.phase === 'reveal') {
    if (round.myPick == null) return <Verdict good={false}>No vote this time</Verdict>
    const tie = round.majority === -1
    return (
      <div className="stack center">
        <Verdict good={round.points > 0}>{tie ? 'Dead heat!' : round.selfAware ? 'Outvoted, and you knew it! ⭐' : round.points > 0 ? 'Called it!' : 'The crowd surprised you!'}</Verdict>
        {round.points > 0 && <p className="phone__score">{pts(round.points)}</p>}
        <p className="muted">{round.counts[0]} picked “{options[0]}”, {round.counts[1]} picked “{options[1]}”.</p>
      </div>
    )
  }

  if (round.myPick != null && !editing) {
    return (
      <Waiting icon="⚖️" title="Locked in!" bulletin={false}>
        <p className="muted">You'd rather <strong>{options[round.myPick]}</strong>, and you think most people picked <strong>{options[round.myPredict]}</strong>.</p>
        <button className="key key--ghost" onClick={() => { setPick(null); setEditing(true) }}>Change</button>
      </Waiting>
    )
  }

  const choose = (i: number) => {
    if (pick == null) { setPick(i); return }
    act('vote', { pick, predict: i })
    setEditing(false)
  }
  return (
    <div className="stack wyr-phone">
      <p className="phone-prompt center">{pick == null ? 'Would you rather…' : 'Which did most people pick?'}</p>
      {options.map((o, i) => (
        <button key={i} className={`key wyr-phone__btn answer-${i}${pick === i ? ' wyr-phone__btn--mine' : ''}`} onClick={() => choose(i)}>
          <span className="wyr__letter" aria-hidden="true">{SIDES[i]}</span> {o}
        </button>
      ))}
      {pick != null && <button className="key key--ghost" onClick={() => setPick(null)}>Back</button>}
      <p className="muted small center">{pick == null ? 'Step 1 of 2: your pick' : `Step 2 of 2: you picked ${SIDES[pick]}. Now guess the crowd.`}</p>
    </div>
  )
}

export const WouldYouRather: GameUi = { Host, Player, music: 0.4 }
