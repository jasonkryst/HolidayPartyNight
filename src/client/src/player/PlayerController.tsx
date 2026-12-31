import { useEffect, useRef, useState, type CSSProperties } from 'react'
import { Avatar } from '../components/Avatar'
import { DENSE_AFTER } from '../components/Garland'
import { Crowned } from '../components/Crowned'
import { GAMES } from '../games'
import { buzz } from '../lib/sound'
import type { GameInfo, PlayerView } from '../lib/types'
import { useEdition, useWords } from '../lib/edition'
import { PrintCertificate } from '../components/Certificate'
import { useWakeLock } from '../lib/wakeLock'
import { GuestPicker } from './GuestPicker'
import { HeadElfLobby } from './HeadElfLobby'
import { ReactionStrip } from '../components/Reactions'
import { HolidayNotes } from '../components/HolidayNotes'
import { MyRecord } from '../components/MyRecord'
import { RotateHint } from '../components/RotateHint'
import { Bulletin } from '../components/Bulletin'
import { Halftime, Paused } from './Halftime'
import { BetPicker, JudgeCard, MissionCard } from './Surprises'

interface Props {
  view: PlayerView
  act: (action: string, data?: unknown) => void
  command: (command: string, data?: unknown) => Promise<string | null | undefined>
  onLeave: () => void
  react: (emoji: string) => void
  sendNote: (to: string | null, text: string, anonymous: boolean) => Promise<string | null | undefined>
}

/** Everything a phone shows. Pure function of the player's snapshot. */
export function PlayerController({ view, act, command, onLeave, react, sendNote }: Props) {
  const w = useWords()
  const ui = view.game ? GAMES[view.game.id] : undefined
  const [error, setError] = useState<string | null>(null)
  const run = async (cmd: string, data?: unknown) => {
    setError(null)
    const err = await command(cmd, data ?? {})
    if (err) setError(err)
  }

  // A little buzz whenever the screen meaningfully changes.
  const phaseKey = `${view.stage}:${view.roundIndex}:${view.phase}`
  const prev = useRef(phaseKey)
  useEffect(() => { if (prev.current !== phaseKey) { prev.current = phaseKey; buzz(20) } }, [phaseKey])

  // Keep the phone awake from the first game to the podium; in the lobby it may sleep (#63).
  useWakeLock(view.stage !== 'lobby')

  return (
    <div className={`phone phone--${view.stage}${view.you.isHeadElf && view.stage !== 'lobby' ? ' phone--elf' : ''}`}>
      <RotateHint want={view.stage === 'playing' ? ui?.orientation ?? 'portrait' : 'portrait'} id={view.game?.id ?? view.stage} />
      <header className="phone__top">
        <Crowned on={view.you.id === view.guestId}><Avatar id={view.you.avatar} size={40} /></Crowned>
        <span className="phone__me">
          <strong>{view.you.name}</strong>
          {view.ending !== 'everyone' && <span>{view.you.score.toLocaleString()} pts{view.stage !== 'lobby' && view.you.rank ? ` · #${view.you.rank}` : ''}</span>}
        </span>
        <span className="phone__code" aria-label={`Room ${view.roomCode}`}>{view.roomCode}</span>
      </header>

      <main className="phone__main">
        {error && <p className="error" role="alert">{error}</p>}
        {view.paused && <Paused view={view} command={command} />}
        {/* Hidden, not removed, while paused: a drawing or a half-typed answer is still there after. */}
        <div className="live" hidden={!!view.paused}>
        {view.stage !== 'lobby' && view.stage !== 'playing' && <MissionCard view={view} />}
        {view.stage !== 'lobby' && view.stage !== 'playing' && <JudgeCard view={view} run={run} />}
        {view.stage === 'lobby' && view.champion?.id === view.you.id && (
          <p className="champion-card"><span aria-hidden="true">🏆</span> You're the defending champion from {view.champion.since}. Hold on to your title!</p>
        )}
        {view.stage === 'lobby' && (view.you.isHeadElf
          ? <HeadElfLobby view={view} run={run} command={command} />
          : <WaitingLobby view={view} onLeave={onLeave} />)}
        {view.stage === 'roundintro' && view.game && <IntroCard game={view.game} view={view} />}
        {view.stage === 'playing' && (view.spectating
          ? <Spectating />
          : ui && <ui.Player view={view} round={view.round} act={act} />)}
        {view.stage === 'roundresults' && <RoundDone view={view} run={run} command={command} />}
        {view.stage === 'finished' && <Finished view={view} />}
        </div>
      </main>

      {/* One docked bar instead of floating buttons, so nothing ever covers the page. */}
      <footer className="phone__dock">
      {view.you.isHeadElf && view.stage !== 'lobby' && (
        <div className="phone__elf">
          <span className="phone__elfbadge">{w('hostEmoji')} {w('host')}</span>
          {view.stage === 'finished'
            ? <button className="key key--gilt key--small" onClick={() => run('playAgain')}>Play again</button>
            : <>
                <button className="key key--ghost key--small" onClick={() => { if (confirm('End the party now and show the podium?')) void run('end') }}>End party</button>
                {view.paused
                  ? <button className="key key--gilt key--small" onClick={() => run('resume')}>▶ Resume</button>
                  : <>
                      <button className="key key--ghost key--small" aria-label="Pause the party" onClick={() => run('pause')}><span aria-hidden="true">❚❚</span></button>
                      <button className="key key--gilt key--small" onClick={() => run('advance')}>{view.stage === 'playing' ? 'Skip ahead' : 'Next'}</button>
                    </>}
              </>}
        </div>
      )}
        <div className="phone__dockrow">
          <ReactionStrip onReact={react} />
          <HolidayNotes view={view} send={sendNote} />
        </div>
      </footer>
    </div>
  )
}

function WaitingLobby({ view, onLeave }: { view: PlayerView; onLeave: () => void }) {
  const w = useWords()
  // The face and chips scale with the screen and the head count (phone.css reads --n), so the whole
  // guest list fits above the dock on a small phone at 16 players; a big party also tightens the spacing.
  const crowded = view.players.length > DENSE_AFTER
  return (
    <section className={`stack center phone__lobby${crowded ? ' phone__lobby--crowded' : ''}`} style={{ '--n': view.players.length } as CSSProperties}>
      <span className="phone__lobby-me"><Avatar id={view.you.avatar} size={120} /></span>
      <h1>You're in, {view.you.name}!</h1>
      <p className="muted">Look at the TV. <strong>{view.headElfName ?? `The ${w('host')}`}</strong> will start the party soon.</p>
      <ul className="chips" aria-label="Who's here">
        {view.players.map((p) => <li key={p.id}><Avatar id={p.avatar} size={28} off={!p.connected} /> {p.name}</li>)}
      </ul>
      <MyRecord />
      <Bulletin />
      <button className="key key--ghost key--small" onClick={onLeave}>Leave party</button>
    </section>
  )
}

function IntroCard({ game, view }: { game: GameInfo; view: PlayerView }) {
  return (
    <section className="stack center">
      <p className="muted">Game {view.roundIndex + 1} of {view.roundCount}</p>
      {view.finale && <p className="finale-banner">🔥 Final game: DOUBLE POINTS!</p>}
      <div className="phone__bigicon" aria-hidden="true">{game.icon}</div>
      <h1>{game.name}</h1>
      <ol className="steps">{game.howTo.map((s) => <li key={s}>{s}</li>)}</ol>
      <Bulletin />
    </section>
  )
}

function Spectating() {
  return (
    <section className="stack center">
      <div className="phone__bigicon" aria-hidden="true">🍿</div>
      <h1>Grab some cocoa</h1>
      <p className="muted">You joined mid-game. Watch the TV — you're in from the next game!</p>
      <Bulletin />
    </section>
  )
}

function RoundDone({ view, run, command }: { view: PlayerView; run: (cmd: string, data?: unknown) => Promise<void>; command: Props['command'] }) {
  return (
    <section className="stack center">
      <p className="muted">After {view.game?.name}</p>
      {view.ending === 'everyone'
        ? <div className="bignum bignum--small" aria-hidden="true">🎉</div>
        : <>
          <div className={`bignum${view.surprises?.bet ? ' bignum--small' : ''}`}>#{view.you.rank}</div>
          <p className="phone__score">{view.you.score.toLocaleString()} points{view.you.roundPoints > 0 ? ` (+${view.you.roundPoints.toLocaleString()} this game)` : ''}</p>
        </>}
      <Halftime view={view} command={command} />
      {view.surprises?.bet ? <BetPicker view={view} run={run} /> : <><p className="muted">{view.ending === 'everyone' ? 'Nice one! Get ready for the next game.' : 'Check the TV for the scoreboard!'}</p><Bulletin /></>}
      {view.you.isHeadElf && <GuestPicker view={view} run={run} />}
    </section>
  )
}

function Finished({ view }: { view: PlayerView }) {
  const w = useWords()
  const r = view.you.rank
  const everyone = view.ending === 'everyone'
  const edition = useEdition(view.edition)
  const line = everyone ? 'You earned an award! 🎉' : r === 1 ? w('place1') : r === 2 ? w('place2') : r === 3 ? w('place3') : 'What a party! 🎉'
  return (
    <section className="stack center">
      {!everyone && <div className="bignum">#{r}</div>}
      <h1>{line}</h1>
      {!everyone && <p className="phone__score">{view.you.score.toLocaleString()} points</p>}
      {view.awards?.filter((a) => a.player.id === view.you.id).map((a) => (
        <div key={a.title} className="award award--phone">
          <span className="award__icon" aria-hidden="true">{a.icon}</span>
          <span className="award__title">{a.title}</span>
          <span className="award__why">{a.why}</span>
          {edition && <PrintCertificate cert={{ icon: a.icon, title: a.title, why: a.why, name: view.you.name, edition: edition.label, emoji: edition.emoji, year: new Date(view.serverNow).getFullYear() }} />}
        </div>
      ))}
      {/* Its points and averages would undo a no-losers party's hidden scores right at the end (#247); the record is on the home page. */}
      {!everyone && <MyRecord justFinished />}
    </section>
  )
}
