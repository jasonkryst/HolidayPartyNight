import { useState } from 'react'
import { Avatar } from '../components/Avatar'
import type { Who } from '../lib/types'
import { Counter, Faces, Verdict, Waiting, pts } from './shared'
import type { GameUi, HostGameProps, PlayerGameProps } from './types'

interface Solved { player: Who; points: number }

/** The TV only counts: the server never sends it a prompt or a guess, so nothing here can give one away. */
function Host({ view, round }: HostGameProps) {
  if (!round?.actor) return null
  const actor: Who = round.actor
  const solved: Solved[] = round.solved ?? []
  const recap = view.phase === 'recap'
  return (
    <div className="stagecol charades">
      <Counter index={round.turn} total={round.turns} label="Actor" />
      <Avatar id={actor.avatar} size={150} />
      <p className="charades__who">
        {view.phase === 'ready' && <><strong>{actor.name}</strong>, take the stage!</>}
        {view.phase === 'act' && <><strong>{actor.name}</strong> is acting</>}
        {recap && <>Take a bow, <strong>{actor.name}</strong>! {round.actorPoints > 0 && pts(round.actorPoints)}</>}
      </p>
      {view.phase === 'ready' && <p className="muted">Everyone else: phones ready. Type what you see!</p>}
      {view.phase !== 'ready' && (
        <div className="charades__counts">
          <p><strong>{solved.length}</strong> solved</p>
          <p><strong>{round.guesses}</strong> {round.guesses === 1 ? 'guess' : 'guesses'}</p>
        </div>
      )}
      {solved.length > 0 && <Faces people={solved.map((s) => s.player)} size={64} />}
      {recap && <p className="muted">The answers are on your phones.</p>}
    </div>
  )
}

const FEEDBACK: Record<string, string> = {
  correct: '🎉 You got it! Here comes the next one…',
  beaten: '😅 Right, but someone just beat you to it!',
  close: '🔥 So close! Keep trying.',
  wrong: 'Nope, guess again!',
}

function Player({ view, round, act }: PlayerGameProps) {
  const [guess, setGuess] = useState('')
  if (!round?.actor) return null
  const actor: Who = round.actor

  if (view.phase === 'recap') {
    const recap: { prompt: string; by: Who | null }[] = round.recap ?? []
    return (
      <div className="stack center">
        <Verdict good={round.turnPoints > 0}>{round.turnPoints > 0 ? pts(round.turnPoints) : round.isActor ? 'Tough crowd!' : 'Next time!'}</Verdict>
        <ul className="charades-recap">
          {recap.map((r, i) => (
            <li key={i}>
              <span className="grow">{r.prompt}</span>
              {r.by ? <><Avatar id={r.by.avatar} size={26} /> {r.by.name}</> : <span className="muted">nobody</span>}
            </li>
          ))}
        </ul>
      </div>
    )
  }

  if (view.phase === 'ready') {
    return round.isActor
      ? <Waiting icon="🎭" title="You're up! Stand where everyone can see you." bulletin={false}><p className="muted">Your first prompt is coming. No words, no sounds!</p></Waiting>
      : <Waiting icon="👀" title={`${actor.name} is getting ready…`} bulletin={false}><p className="muted">Watch them, and type what you see.</p></Waiting>
  }

  if (round.isActor) {
    return (
      <div className="stack center">
        <p className="muted">Act this out. Don't show your phone!</p>
        <p className="charades-prompt">{round.prompt}</p>
        <p className="muted">Worth {pts(round.points)} · solved so far: {round.solvedCount}</p>
        <button className="key key--kraft key--block" onClick={() => act('pass', { number: round.number })}>Pass, next one ⏭️</button>
      </div>
    )
  }

  return (
    <form className="stack" onSubmit={(e) => { e.preventDefault(); if (guess.trim()) { act('guess', { text: guess.trim() }); setGuess('') } }}>
      <p className="phone-prompt center">What is {actor.name} acting out?</p>
      <input className="input" aria-label="Your guess" placeholder="Your guess…" maxLength={round.maxLength} autoComplete="off" autoCorrect="off" enterKeyHint="send" value={guess} onChange={(e) => setGuess(e.target.value)} />
      <button className="key key--gilt key--block" disabled={!guess.trim()}>Guess</button>
      <p className="center charades-feedback" role="status">{FEEDBACK[round.feedback] ?? ''}</p>
      {round.turnPoints > 0 && <p className="center muted">This turn: {pts(round.turnPoints)}</p>}
    </form>
  )
}

export const CharadesRelay: GameUi = { Host, Player, music: 0.3 }
