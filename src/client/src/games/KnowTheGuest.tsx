import { useState } from 'react'
import { Avatar } from '../components/Avatar'
import { Crowned } from '../components/Crowned'
import type { Who } from '../lib/types'
import { Counter, Verdict, pts } from './shared'
import type { GameUi, HostGameProps, PlayerGameProps } from './types'

interface Guess { player: Who; text: string; right: boolean }

function Host({ view, round }: HostGameProps) {
  if (!round?.prompt) return null
  const guest: Who = round.guest
  const revealing = view.phase === 'reveal'
  const guesses: Guess[] = round.guesses ?? []
  return (
    <div className="stagecol ktg">
      {!revealing && <Counter index={round.index} total={round.total} />}
      <p className="ktg__about"><Crowned on={!revealing}><Avatar id={guest.avatar} size={64} /></Crowned> {revealing && round.truth ? <><strong>{guest.name}</strong> said…</> : <>About <strong>{guest.name}</strong></>}</p>
      <div className="tag prompt-tag prompt-tag--compact">{round.prompt}</div>
      {!revealing && <p className="counter">What will {guest.name} say? <strong>{round.answered.length}</strong> of {view.players.filter((p) => p.connected).length} in</p>}
      {revealing && !round.truth && <p className="ktg__truth">{guest.name} isn't telling! 🤐</p>}
      {revealing && round.truth && (
        <>
          <p className="ktg__truth">“{round.truth}”</p>
          <ul className="estimates">
            {guesses.map((g) => (
              <li key={g.player.id} className={g.right ? 'estimates--win' : ''}>
                <Avatar id={g.player.avatar} size={40} />
                <span className="grow">{g.player.name}</span>
                <span className="estimates__guess">{g.text}</span>
                <span className="estimates__pts">{g.right ? '✓' : ''}</span>
              </li>
            ))}
          </ul>
          {!guesses.some((g) => g.right) && <p className="muted">Nobody got it. {guest.name} is a mystery!</p>}
        </>
      )}
    </div>
  )
}

function Player(props: PlayerGameProps) {
  return <Question key={props.round?.index ?? -1} {...props} />
}

function Question({ view, round, act }: PlayerGameProps) {
  const [text, setText] = useState('')
  if (!round?.prompt) return null
  const { isGuest, myAnswer } = round as { isGuest: boolean; myAnswer: string | null }
  const name = round.guest.name

  if (view.phase === 'reveal') {
    return (
      <div className="stack center">
        {isGuest
          ? <Verdict good={round.rightCount > 0}>{!round.truth ? 'You kept that one secret!' : round.rightCount > 0 ? `${round.rightCount} knew you! 👑` : 'You\'re a mystery!'}</Verdict>
          : <Verdict good={round.right}>{round.right ? 'You know them well!' : !round.truth ? `${name} isn't telling!` : myAnswer ? 'Not this time!' : 'No guess'}</Verdict>}
        {round.points > 0 && <p className="phone__score">{pts(round.points)}</p>}
        {!isGuest && round.truth && <p className="muted">{name} said <strong>{round.truth}</strong></p>}
      </div>
    )
  }

  return (
    <form className="stack" onSubmit={(e) => { e.preventDefault(); if (text.trim()) { act('answer', { text: text.trim() }); setText('') } }}>
      <Counter index={round.index} total={round.total} />
      <p className="muted">{isGuest ? '👑 About you. Be honest, and keep it short!' : `What will ${name} say?`}</p>
      <p className="phone-prompt">{round.prompt}</p>
      <input className="input" maxLength={round.maxLength} value={text} onChange={(e) => setText(e.target.value)} aria-label={isGuest ? 'Your answer' : 'Your guess'}
        placeholder={isGuest ? 'Your answer…' : 'Your guess…'} autoComplete="off" enterKeyHint="send" />
      <button className="key key--gilt key--block" disabled={!text.trim()}>{myAnswer ? 'Change it' : 'Lock it in'}</button>
      {myAnswer && <p className="center" role="status">Locked in: <strong>{myAnswer}</strong></p>}
    </form>
  )
}

export const KnowTheGuest: GameUi = { Host, Player, music: 0.45 }
