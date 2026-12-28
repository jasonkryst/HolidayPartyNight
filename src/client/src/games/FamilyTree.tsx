import type { Who } from '../lib/types'
import { Counter, Faces, SHAPES, Verdict, Waiting, pts } from './shared'
import type { GameUi, HostGameProps, PlayerGameProps } from './types'

function Host({ view, round }: HostGameProps) {
  if (!round?.choices) return null
  const revealing = view.phase === 'reveal'
  const results: { player: Who; choice: number }[] = round.results ?? []
  return (
    <div className="stagecol">
      <Counter index={round.index} total={round.total} />
      <div className="tag prompt-tag prompt-tag--compact">{round.prompt}</div>
      <ol className="choices">
        {round.choices.map((c: string, i: number) => (
          <li key={i} className={`choice answer-${i}${!revealing ? '' : i === round.correct ? ' choice--right' : ' choice--wrong'}`}>
            <span className="choice__shape" aria-hidden="true">{SHAPES[i]}</span>
            <span className="choice__text">{c}</span>
            {revealing && <Faces people={results.filter((r) => r.choice === i).map((r) => r.player)} size={36} />}
          </li>
        ))}
      </ol>
      <p className="counter">
        {round.quizmaster && <>Quizmaster: <strong>{round.quizmaster.name}</strong> · </>}
        <strong>{round.answered.length}</strong> of {round.players} answered
      </p>
    </div>
  )
}

function Player({ view, round, act }: PlayerGameProps) {
  if (!round?.choices) return null
  const revealing = view.phase === 'reveal'
  const answer = round.correct == null ? null : <p className="muted">The answer {revealing ? 'was' : 'is'} <strong>{round.choices[round.correct]}</strong></p>

  if (round.isQuizmaster) {
    return revealing
      ? <div className="stack center"><Verdict good={round.points > 0}>{round.points > 0 ? 'They know their stuff!' : 'You stumped them!'}</Verdict>{round.points > 0 && <p className="phone__score">{pts(round.points)}</p>}{answer}</div>
      : <Waiting icon="🎓" title="You're the quizmaster" bulletin={false}><p className="phone-prompt">{round.prompt}</p>{answer}<p className="muted">{round.answeredCount} answered. Keep a straight face!</p></Waiting>
  }
  if (revealing) {
    const right = round.myChoice === round.correct
    return (
      <div className="stack center">
        <Verdict good={right}>{round.myChoice == null ? 'Too slow!' : right ? 'You know your family!' : 'Not quite'}</Verdict>
        {right && <p className="phone__score">{pts(round.points)}</p>}
        {answer}
      </div>
    )
  }
  if (round.myChoice != null) return <Waiting icon={SHAPES[round.myChoice]} title="Locked in!"><p className="muted">{round.choices[round.myChoice]}</p></Waiting>
  return (
    <div className="stack">
      <p className="phone-prompt center">{round.prompt}</p>
      <div className="list-buttons">
        {round.choices.map((c: string, i: number) => (
          <button key={i} className={`key answer-${i}`} onClick={() => act('answer', { choice: i })}><span aria-hidden="true">{SHAPES[i]}</span> {c}</button>
        ))}
      </div>
    </div>
  )
}

export const FamilyTree: GameUi = { Host, Player, music: 0.4 }
