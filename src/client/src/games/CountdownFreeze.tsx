import { useRef } from 'react'
import { Avatar } from '../components/Avatar'
import { serverTime } from '../lib/clock'
import { buzz } from '../lib/sound'
import type { Who } from '../lib/types'
import { Counter, Verdict, Waiting, pts } from './shared'
import type { GameUi, HostGameProps, PlayerGameProps } from './types'

interface Stop { seconds: number; points: number; bullseye: boolean }

const secs = (s: number) => `${s.toFixed(2)} s`

function Host({ view, round }: HostGameProps) {
  if (round?.index == null) return null
  const results: { player: Who; stop: Stop }[] = round.results ?? []
  const revealing = view.phase === 'result'
  return (
    <div className="stagecol freeze">
      <Counter index={round.index} total={round.total} label="Round" />
      {/* Nothing here may move or tick: it would do the counting for people. */}
      <p className="freeze__face">10.0<small>seconds</small></p>
      {!revealing && (
        <>
          <p className="freeze__how">Tap START. Count to ten in your head. Tap STOP.</p>
          <p className="counter"><strong>{round.answered.length}</strong> of {view.players.filter((p) => p.connected).length} have stopped</p>
        </>
      )}
      {revealing && results.length === 0 && <p className="freeze__how">Nobody stopped the clock!</p>}
      {revealing && results.length > 0 && (
        <ol className="estimates">
          {results.map(({ player, stop }, i) => (
            <li key={player.id} className={i === 0 ? 'estimates--win' : ''}>
              <span className="estimates__rank">{i + 1}</span>
              <Avatar id={player.avatar} size={40} />
              <span className="grow">{player.name}</span>
              <span className="estimates__guess">{stop.bullseye && '🎯 '}{secs(stop.seconds)}</span>
              <span className="estimates__pts">{stop.points > 0 ? pts(stop.points) : ''}</span>
            </li>
          ))}
        </ol>
      )}
    </div>
  )
}

function Player({ view, round, act }: PlayerGameProps) {
  return <Counting key={round?.index ?? -1} view={view} round={round} act={act} />
}

function Counting({ view, round, act }: PlayerGameProps) {
  // The gap between taps is measured on this phone's own steady clock, then sent as server times.
  const start = useRef<{ at: number; mark: number } | null>(null)
  if (round?.index == null) return null
  const mine = round.mine as Stop | null

  const tap = () => {
    if (!round.started) {
      start.current ??= { at: serverTime(), mark: performance.now() } // a second tap resends, in case the first was lost
      act('start', { at: start.current.at })
    } else {
      const s = start.current // gone if the page was reloaded mid-count
      act('stop', { at: s ? s.at + performance.now() - s.mark : serverTime() })
    }
    buzz(40)
  }

  return (
    <div className="stack center">
      <Counter index={round.index} total={round.total} label="Round" />
      {view.phase === 'count' && !round.stopped && (
        <>
          <p className="phone-prompt">{round.started ? 'Counting… stop at ten!' : 'Ready to count to ten?'}</p>
          <button className={`key ${round.started ? '' : 'key--gilt '}freeze__btn`} onPointerDown={(e) => { e.preventDefault(); tap() }}
            onKeyDown={(e) => { if (!e.repeat && (e.key === 'Enter' || e.key === ' ')) { e.preventDefault(); tap() } }}>
            {round.started ? 'STOP' : 'START'}
          </button>
        </>
      )}
      {view.phase === 'count' && round.stopped && <Waiting icon="🤐" title="Stopped!" bulletin={false}><p>Shh… others are still counting.</p></Waiting>}
      {view.phase === 'result' && (mine
        ? (
          <>
            <p className="freeze__mine">{secs(mine.seconds)}</p>
            <Verdict good={mine.points > 0}>{mine.bullseye ? 'Bullseye! 🎯' : mine.points >= 300 ? 'So close!' : mine.seconds < 10 ? 'Too fast!' : 'Too slow!'}</Verdict>
            {mine.points > 0 && <p className="phone__score">{pts(mine.points)}</p>}
          </>
        )
        : <Verdict good={false}>{round.started ? 'Lost count!' : 'No count this time'}</Verdict>)}
    </div>
  )
}

/** Silent on purpose: a beat is a metronome. */
export const CountdownFreeze: GameUi = { Host, Player, music: 0 }
