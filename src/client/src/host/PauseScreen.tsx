import { Avatar } from '../components/Avatar'
import type { HostView, Predictions } from '../lib/types'

/** The TV while the party is paused. */
export function PauseScreen({ view }: { view: HostView }) {
  const p = view.predictions
  return (
    <section className="paused" aria-live="polite">
      <div className="paused__icon" aria-hidden="true">{view.occasion?.emoji ?? '☕'}</div>
      <h1 className="paused__title">{view.paused?.title}</h1>
      <p className="muted">{view.paused?.text}</p>
      {p?.open && (
        <div className="paused__call">
          <p>🔮 Halftime predictions: <strong>{p.first}</strong> or <strong>{p.second}</strong>?</p>
          <p>Predict the final score on your phone. <strong>{p.count}</strong> in so far.</p>
        </div>
      )}
      {p && !p.open && <Picks p={p} />}
    </section>
  )
}

/** On the scores screen: predictions still to be settled, or just settled. */
export function FinalWhistle({ view }: { view: HostView }) {
  const p = view.predictions
  const last = view.roundIndex >= view.playlist.length - 1
  return p && !p.open && (p.waiting || (p.final && last)) ? <Picks p={p} /> : null
}

function Picks({ p }: { p: Predictions }) {
  return (
    <div className="picks">
      <p className="picks__head">
        {p.final ? <>🏁 Final score: <strong>{p.first} {p.final[0]} – {p.final[1]} {p.second}</strong></> : <>🔮 Predictions: <strong>{p.first} – {p.second}</strong></>}
      </p>
      <ul className="picks__list">
        {(p.picks ?? []).map((x) => (
          <li key={x.player.id}>
            <Avatar id={x.player.avatar} size={36} /> <span className="picks__name">{x.player.name}</span> <strong>{x.pick[0]}–{x.pick[1]}</strong>
            {p.final && x.points > 0 && <span className="picks__pts">+{x.points}</span>}
          </li>
        ))}
      </ul>
    </div>
  )
}
