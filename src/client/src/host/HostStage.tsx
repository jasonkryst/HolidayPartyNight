import { FinalWhistle, PauseScreen } from './PauseScreen'
import { NewsTicker, tickerVisible } from '../components/NewsTicker'
import { track } from '../lib/analytics'
import { useEffect, useMemo, useRef, useState } from 'react'
import { Avatar } from '../components/Avatar'
import { Crowned } from '../components/Crowned'
import { Confetti } from '../components/Confetti'
import { FitBox } from '../components/FitBox'
import { DENSE_AFTER, Garland } from '../components/Garland'
import { QrCode } from '../components/QrCode'
import { Timer } from '../components/Timer'
import { GAMES } from '../games'
import { useCountdown } from '../lib/clock'
import { musicEnabled, playCue, playSong, setMusicLevel, startMusic, stopMusic } from '../lib/sound'
import type { HostPlayer, HostView, Shoutout } from '../lib/types'
import { useEdition, useWords } from '../lib/edition'
import type { DaylightMode } from '../lib/daylight'

interface Props {
  view: HostView
  query: <T>(what: string) => Promise<T | undefined>
  onNext: () => void
  onLeave: () => void
  /** A watch-only extra screen: no keyboard advance, no "New party", no analytics. */
  readOnly?: boolean
  /** The main TV's link for extra screens; shown behind "Add a screen". */
  watchUrl?: string | null
  /** Daytime mode (light background) on this screen and its Auto/Day/Evening button. Any screen may change its own. */
  daylight?: Daylight
}

interface Daylight { mode: DaylightMode; light: boolean; cycle: () => void }
const DAYLIGHT_LABEL: Record<DaylightMode, string> = { auto: '🌗 Auto', day: '☀️ Day', night: '🌙 Evening' }

/** The TV's text size at a 1920×1080 window, which every fixed pixel size on the TV was designed for. */
const DESIGN_FONT_PX = 24.9

/**
 * TVs run anywhere from 1280×720 (a 4K set at 300% Windows scaling) to 3840×2160 (100%).
 * Text scales with the window; this sets --px so pixel-sized things (avatars, timers) keep pace.
 */
function useTvScale() {
  const ref = useRef<HTMLDivElement>(null)
  useEffect(() => {
    const el = ref.current
    if (!el) return
    const update = () => {
      const font = parseFloat(getComputedStyle(el).fontSize) || DESIGN_FONT_PX
      el.style.setProperty('--px', Math.min(3.5, Math.max(0.6, font / DESIGN_FONT_PX)).toFixed(3))
    }
    update()
    window.addEventListener('resize', update)
    return () => window.removeEventListener('resize', update)
  }, [])
  return ref
}

/** The scores stay up for 16 seconds: about four shout-outs. */
const SPOTLIGHT_MS = 4000
const SPOTLIGHT_PER_BREAK = 4

/** Everything the TV shows. A pure function of the latest host snapshot. */
export function HostStage({ view, query, onNext, onLeave, readOnly = false, watchUrl, daylight }: Props) {
  const ui = view.game ? GAMES[view.game.id] : undefined

  const paused = !!view.paused
  const finaleSong = useEdition()?.finaleSongs?.[view.occasion?.id ?? '']

  useEffect(() => {
    setMusicLevel(paused ? 0 : view.stage === 'playing' ? ui?.music ?? 0.5 : view.stage === 'finished' && finaleSong ? 0 : 1)
  }, [view.stage, ui, finaleSong, paused])

  // The occasion's song at the podium (Birthday), after the finale fanfare.
  useEffect(() => {
    if (view.stage === 'finished' && finaleSong) return playSong(finaleSong, 3)
  }, [view.stage, finaleSong])

  // Analytics (only the main TV reports, so each event counts once per party). No names or codes.
  const players = view.players.length
  useEffect(() => {
    if (readOnly) return
    if (view.stage === 'roundintro' && view.game) track('game_started', { game_id: view.game.id, round: view.roundIndex + 1, players })
    if (view.stage === 'finished') track('party_finished', { games: view.roundIndex + 1, players })
    // eslint-disable-next-line react-hooks/exhaustive-deps -- once per stage change, not per player count
  }, [view.stage, view.roundIndex])

  // Keyboard / TV-remote: Enter or → advances (on the main TV only).
  useEffect(() => {
    if (readOnly) return
    const onKey = (e: KeyboardEvent) => {
      if (e.target instanceof HTMLInputElement) return
      if (e.key === 'Enter' || e.key === 'ArrowRight' || e.key === 'MediaPlayPause') onNext()
    }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [onNext, readOnly])

  const answered: string[] = useMemo(() => answeredIds(view), [view])
  const root = useTvScale()

  return (
    <div ref={root} className={`tv tv--${view.stage}`}>
      <Garland players={view.players} active={answered} showScores={view.stage !== 'lobby' && view.ending !== 'everyone'} guestId={view.guestId} championId={view.champion?.id} />
      <main className="tv__main">
        {paused && <FitBox min={0.5}><PauseScreen view={view} /></FitBox>}
        {/* Hidden, not removed, while paused: a game's screen keeps what it had (a half-finished drawing). */}
        <div className="live" hidden={paused}>
        {/* Every screen shrinks to fit: a browser window with toolbars, or 16 players, never slides under the ticker. */}
        {view.stage === 'lobby' && <FitBox min={0.5}><Lobby view={view} /></FitBox>}
        {view.stage === 'roundintro' && <FitBox min={0.5}><Intro view={view} /></FitBox>}
        {view.stage === 'playing' && ui && (
          <section className="tv__round" aria-live="polite">
            <header className="tv__roundhead">
              <span className="tv__gamename">{view.game!.icon} {view.game!.name}{view.finale && <span className="finale-chip">×2</span>}</span>
              {view.phaseEndsAt > 0 && <Timer endsAt={view.phaseEndsAt} size={110} ticks />}
            </header>
            <FitBox min={0.5}><ui.Host view={view} round={view.round} query={query} /></FitBox>
          </section>
        )}
        {view.stage === 'roundresults' && <FitBox min={0.5}><Results view={view} /></FitBox>}
        {view.stage === 'finished' && <FitBox min={0.5}><Podium view={view} /></FitBox>}
        </div>
      </main>
      <NewsTicker view={view} hidden={!tickerVisible(view)} />
      <TvFooter view={view} onLeave={onLeave} readOnly={readOnly} watchUrl={watchUrl} daylight={daylight} />
    </div>
  )
}

function answeredIds(view: HostView): string[] {
  const r = view.round
  if (!r || view.stage !== 'playing') return []
  // Which list means "this player has acted" depends on the phase.
  const ids = (xs: { player: { id: string } }[] | undefined) => xs?.map((x) => x.player.id)
  const byPhase: Record<string, string[] | undefined> = {
    vote: r.voted, write: r.written, clue: r.clued, guess: r.guessed ?? ids(r.solved), sort: r.locked,
    bid: r.bid, drop: ids(r.drops), pick: r.picked, draw: ids(r.solved), answer: r.answered, question: r.answered,
  }
  return byPhase[view.phase ?? ''] ?? r.answered ?? r.voted ?? r.written ?? r.picked ?? r.guessed ?? ids(r.solved) ?? []
}

function joinUrl(code: string) {
  return `${window.location.origin}/join/${code}`
}

function Lobby({ view }: { view: HostView }) {
  const w = useWords()
  const head = view.players.find((p) => p.isHeadElf)
  const champion = view.players.find((p) => p.id === view.champion?.id)
  const url = joinUrl(view.roomCode)
  return (
    <section className="lobby">
      <div className="lobby__join">
        <h1 className="lobby__title">{w('titleTop')}<br />{w('titleBottom')}</h1>
        {view.occasion && <p className="lobby__occasion"><span aria-hidden="true">{view.occasion.emoji}</span> {view.occasion.label}</p>}
        <p className="lobby__how">Grab your phone and scan, or visit <strong>{window.location.host}</strong></p>
        <div className="lobby__codewrap">
          <QrCode text={url} size={240} />
          <div className="tag lobby__code" aria-label={`Room code ${view.roomCode.split('').join(' ')}`}>
            <span className="lobby__codelabel">Room code</span>
            <span className="lobby__codevalue">{view.roomCode}</span>
          </div>
        </div>
      </div>
      <div className="lobby__status">
        {view.players.length === 0 && <p className="lobby__waiting">{w('lobbyWaiting')}</p>}
        {view.players.length > 0 && (
          <>
            <p className="lobby__count">{view.players.length} of {view.maxPlayers} {w('players')} are here</p>
            <p className="lobby__waiting">{head ? <><strong>{head.name}</strong> is the {w('host')} and starts the party from their phone.</> : `Waiting for the ${w('host')} to reconnect…`}</p>
            {champion && <p className="lobby__champion"><span aria-hidden="true">🏆</span> <strong>{champion.name}</strong> is back to defend the {view.champion!.since} title!</p>}
          </>
        )}
        <ol className="lobby__playlist" aria-label="Tonight's games">
          {view.playlist.map((g, i) => (
            <li key={`${g.id}-${i}`}><span aria-hidden="true">{g.icon}</span> {g.name}</li>
          ))}
        </ol>
        {(view.pace === 'relaxed' || view.occasion?.relaxed) && <p className="muted">Relaxed pace: extra time on every timer.</p>}
      </div>
    </section>
  )
}

function Intro({ view }: { view: HostView }) {
  const g = view.game!
  const left = useCountdown(view.stageEndsAt)
  const champion = view.roundIndex === 0 ? view.players.find((p) => p.id === view.champion?.id) : undefined
  return (
    <section className="intro">
      <p className="intro__round">Game {view.roundIndex + 1} of {view.playlist.length}</p>
      {champion && <p className="intro__champion"><span aria-hidden="true">🏆</span> {champion.name} defends the {view.champion!.since} title. Can anyone stop them?</p>}
      {view.finale && <p className="finale-banner">🔥 Final game: DOUBLE POINTS! 🔥</p>}
      <div className="intro__icon" aria-hidden="true">{g.icon}</div>
      <h1 className="intro__name">{g.name}</h1>
      <p className="intro__tagline">{g.tagline}</p>
      <ol className="intro__steps">
        {g.howTo.map((s) => <li key={s}>{s}</li>)}
      </ol>
      <div className="intro__bar" aria-hidden="true"><span style={{ width: `${Math.min(100, (left / (view.introSeconds || 10)) * 100)}%` }} /></div>
    </section>
  )
}

function Results({ view }: { view: HostView }) {
  const ranked = view.ranking.map((id) => view.players.find((p) => p.id === id)!).filter(Boolean)
  const next = view.playlist[view.roundIndex + 1]
  return (
    <section className="results">
      <h1 className="results__title">After {view.game?.name}</h1>
      <Scoreboard players={ranked} guestId={view.guestId} plain={view.ending === 'everyone'} />
      <FinalWhistle view={view} />
      {view.spotlight && <Spotlight view={view} wall={view.spotlight} />}
      <div className="results__foot">
        <p className="results__next">{view.predictions?.waiting ? 'The podium is waiting for the final whistle… 🏁' : next ? <>Up next: <strong>{next.icon} {next.name}</strong></> : view.ending === 'everyone' ? 'Next: an award for everyone! 🎉' : 'Next: crowning the champion! 👑'}</p>
        {view.surprises?.betsOpen && (
          <p className="results__bets">🎯 Side bets are open on your phones: who wins {next?.name}? <strong>{view.surprises.betCount}</strong> {view.surprises.betCount === 1 ? 'bet' : 'bets'} in</p>
        )}
      </div>
    </section>
  )
}

/** Between games: shout-outs to the guest of honor, a few at a time, picking up where the last break stopped. */
function Spotlight({ view, wall }: { view: HostView; wall: Shoutout[] }) {
  const w = useWords()
  const guest = view.players.find((p) => p.id === view.guestId)
  const [step, setStep] = useState(0)
  useEffect(() => {
    const id = setInterval(() => setStep((s) => s + 1), SPOTLIGHT_MS)
    return () => clearInterval(id)
  }, [])
  if (!guest) return null
  const s = wall[(view.roundIndex * SPOTLIGHT_PER_BREAK + step) % wall.length]
  return (
    <div className="spotlight">
      <p className="spotlight__to"><span aria-hidden="true">👑</span> To {guest.name}</p>
      <p key={`${s.id}-${step}`} className="spotlight__msg">
        “{s.text}” <span className="spotlight__from">{s.avatar && <Avatar id={s.avatar} size={34} />} {s.from ?? w('anonName')}</span>
      </p>
    </div>
  )
}

/** The standings; `plain` (a no-losers party, #247) lists everyone with no places, bars or points. */
export function Scoreboard({ players, guestId, plain = false }: { players: HostPlayer[]; guestId?: string | null; plain?: boolean }) {
  const max = Math.max(1, ...players.map((p) => p.score))
  return (
    // More than 6 players: two columns (top half left, the rest right) so everyone fits on the TV;
    // past 10 (up to 16) the rows get slimmer too.
    <ol className={`board${plain ? ' board--plain' : ''}${players.length > 6 ? ' board--two' : ''}${players.length > DENSE_AFTER ? ' board--dense' : ''}`} style={players.length > 6 ? { gridTemplateRows: `repeat(${Math.ceil(players.length / 2)}, auto)` } : undefined}>
      {players.map((p, i) => (
        <li key={p.id} className="board__row" style={{ animationDelay: `${i * 70}ms` }}>
          {!plain && <span className="board__place">{i + 1}</span>}
          <Crowned on={p.id === guestId}><Avatar id={p.avatar} size={56} off={!p.connected} /></Crowned>
          <span className="board__name">{p.name}</span>
          {!plain && <>
            <span className="board__bar"><span style={{ width: `${(p.score / max) * 100}%` }} /></span>
            {p.roundPoints > 0 && <span className="board__delta">+{p.roundPoints.toLocaleString()}</span>}
            <span className="board__score">{p.score.toLocaleString()}</span>
          </>}
        </li>
      ))}
    </ol>
  )
}

/** Alternates between the podium and the awards ceremony. */
function Podium({ view }: { view: HostView }) {
  // A no-losers party (#247) has no podium: everyone's award is the ending.
  if (view.ending === 'everyone') return <Awards view={view} everyone />
  return <RankedEnding view={view} />
}

function RankedEnding({ view }: { view: HostView }) {
  const awards = view.awards ?? []
  const [showAwards, setShowAwards] = useState(false)
  useEffect(() => {
    if (!awards.length) return
    const id = setTimeout(() => setShowAwards((s) => !s), showAwards ? 7000 + awards.length * 1600 : 9000)
    return () => clearTimeout(id)
  }, [showAwards, awards.length])
  return showAwards && awards.length ? <Awards view={view} /> : <PodiumSteps view={view} />
}

function Awards({ view, everyone = false }: { view: HostView; everyone?: boolean }) {
  const w = useWords()
  const awards = view.awards ?? []
  const many = awards.length > 6
  useEffect(() => { playCue('fanfare') }, [])
  return (
    <section className={`awards${everyone ? ' awards--everyone' : ''}`}>
      {everyone && <Confetti run />}
      <h1 className="podium__title">{everyone ? '🎉 An award for everyone!' : '🏅 Awards night'}</h1>
      <ul className={`awards__grid${many ? ' awards__grid--many' : ''}`}>
        {awards.map((a, i) => (
          <li key={a.title} className="award" style={{ animationDelay: `${0.3 + i * (many ? 0.35 : 0.9)}s` }}>
            <span className="award__icon" aria-hidden="true">{a.icon}</span>
            <span className="award__title">{a.title}</span>
            <span className="award__who"><Avatar id={a.player.avatar} size={44} /> {a.player.name}</span>
            <span className="award__why">{a.why}</span>
          </li>
        ))}
      </ul>
      {everyone && <p className="muted">The {w('host')} can start another party from their phone.</p>}
    </section>
  )
}

function PodiumSteps({ view }: { view: HostView }) {
  const w = useWords()
  const ranked = view.ranking.map((id) => view.players.find((p) => p.id === id)!).filter(Boolean)
  const [a, b, c] = ranked
  const rest = ranked.slice(3)
  return (
    <section className="podium">
      <Confetti run />
      <h1 className="podium__title">{a ? w('winTv', { name: a.name }) : 'What a party!'}</h1>
      <div className="podium__steps">
        {[b, a, c].map((p, i) => p && (
          <div key={p.id} className={`podium__step podium__step--${['second', 'first', 'third'][i]}`}>
            <Crowned on={p.id === view.guestId}><Avatar id={p.avatar} size={i === 1 ? 150 : 110} /></Crowned>
            <span className="podium__name">{p.name}</span>
            <span className="podium__score">{p.score.toLocaleString()}</span>
            <span className="podium__block">{['2', '1', '3'][i]}</span>
          </div>
        ))}
      </div>
      {rest.length > 0 && (
        <ol className="podium__rest" start={4}>
          {rest.map((p) => <li key={p.id}><Avatar id={p.avatar} size={40} /> {p.name} <span>{p.score.toLocaleString()}</span></li>)}
        </ol>
      )}
      <p className="muted">The {w('host')} can start another party from their phone.</p>
    </section>
  )
}

function TvFooter({ view, onLeave, readOnly, watchUrl, daylight }: { view: HostView; onLeave: () => void; readOnly: boolean; watchUrl?: string | null; daylight?: Daylight }) {
  const [music, setMusic] = useState(musicEnabled())
  const [adding, setAdding] = useState(false)
  const [full, setFull] = useState(!!document.fullscreenElement)
  useEffect(() => {
    const f = () => setFull(!!document.fullscreenElement)
    document.addEventListener('fullscreenchange', f)
    return () => document.removeEventListener('fullscreenchange', f)
  }, [])
  return (
    <footer className="tv__footer">
      <span className="tv__joinhint">Join at <strong>{window.location.host}</strong> with code <strong className="tv__code">{view.roomCode}</strong></span>
      <span className="row">
        <button className="key key--ghost key--small" onClick={() => { if (music) stopMusic(); else startMusic(); setMusic(!music) }}>
          {music ? 'Music on' : 'Music off'}
        </button>
        <button className="key key--ghost key--small" onClick={() => full ? document.exitFullscreen() : document.documentElement.requestFullscreen().catch(() => {})}>
          {full ? 'Exit full screen' : 'Full screen'}
        </button>
        {daylight && (
          <button
            className="key key--ghost key--small tv__daylight"
            data-mode={daylight.mode}
            aria-label={`Screen brightness: ${daylight.mode === 'auto' ? `Auto (${daylight.light ? 'day' : 'evening'} now)` : daylight.mode === 'day' ? 'Day' : 'Evening'}. Change`}
            title="Auto follows this screen's clock: light from 7am to 6pm"
            onClick={daylight.cycle}
          >
            {DAYLIGHT_LABEL[daylight.mode]}
          </button>
        )}
        {readOnly && <span className="tv__watching">📺 Watch-only screen</span>}
        {!readOnly && watchUrl && (
          <button className="key key--ghost key--small" onClick={() => setAdding(true)}>Add a screen</button>
        )}
        {!readOnly && (
          <button className="key key--ghost key--small" onClick={() => { if (confirm('End this party on the TV? Everyone will need a new code.')) onLeave() }}>
            New party
          </button>
        )}
      </span>
      {adding && watchUrl && <AddScreen url={watchUrl} onClose={() => setAdding(false)} />}
    </footer>
  )
}

/**
 * The link for a second TV: it shows the party and controls nothing. Kept behind a button, not on the
 * lobby, so it isn't on screen for everyone (phones only need the room code).
 */
function AddScreen({ url, onClose }: { url: string; onClose: () => void }) {
  const close = useRef<HTMLButtonElement>(null)
  useEffect(() => {
    close.current?.focus()
    // Capture phase, so Enter/→ here closes the panel instead of advancing the party.
    const onKey = (e: KeyboardEvent) => { if (['Escape', 'Enter', 'ArrowRight'].includes(e.key)) { e.preventDefault(); e.stopImmediatePropagation(); onClose() } }
    window.addEventListener('keydown', onKey, true)
    return () => window.removeEventListener('keydown', onKey, true)
  }, [onClose])
  return (
    <div className="addscreen" role="dialog" aria-modal="true" aria-labelledby="addscreen-title" onClick={onClose}>
      <div className="addscreen__card" onClick={(e) => e.stopPropagation()}>
        <h2 id="addscreen-title">Add another screen</h2>
        <p>Open this link on a second TV or laptop. It shows the party, but it can't skip, pause or end anything.</p>
        <QrCode text={url} size={220} label="QR code for a watch-only screen" />
        <code className="addscreen__url">{url}</code>
        <p className="muted">Keep this link for screens you trust. Starting a new party makes a new one.</p>
        <button ref={close} className="key key--gilt" onClick={onClose}>Done</button>
      </div>
    </div>
  )
}
