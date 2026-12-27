import { useEffect, useRef, useState } from 'react'
import { Avatar } from '../components/Avatar'
import { avatarOf } from '../lib/avatars'
import { useWords } from '../lib/edition'
import { useCountdown } from '../lib/clock'
import { buzz } from '../lib/sound'
import type { Who } from '../lib/types'
import { Waiting, pts } from './shared'
import type { GameUi, HostGameProps, PlayerGameProps } from './types'

/** A snowman that grows: base, then middle, then head, then a top hat for the overachievers. */
function Snowman({ size, melting }: { size: number; melting?: boolean }) {
  const stage = (lo: number, hi: number, max: number) => Math.max(0, Math.min(1, (size - lo) / (hi - lo))) * max
  const base = 6 + stage(0, 45, 30)
  const mid = stage(45, 95, 22)
  const head = stage(95, 140, 15)
  const hat = size >= 160
  const by = 196 - base
  const my = by - base - mid + 6
  const hy = my - mid - head + 5
  return (
    <svg viewBox="0 0 100 200" className={`snowman${melting ? ' snowman--melt' : ''}`} aria-hidden="true">
      <ellipse cx="50" cy="197" rx={base * 1.1} ry="3" fill="rgb(0 0 0 / 0.25)" />
      <circle cx="50" cy={by} r={base} fill="#f7fbff" stroke="#cfe6f5" strokeWidth="2" />
      {mid > 0 && <circle cx="50" cy={my} r={mid} fill="#f7fbff" stroke="#cfe6f5" strokeWidth="2" />}
      {mid > 8 && [0, 1, 2].map((i) => <circle key={i} cx="50" cy={my - mid * 0.4 + i * mid * 0.4} r="1.8" fill="#1d2a24" />)}
      {head > 0 && <circle cx="50" cy={hy} r={head} fill="#f7fbff" stroke="#cfe6f5" strokeWidth="2" />}
      {head > 9 && (
        <>
          <circle cx="45" cy={hy - 2} r="1.6" fill="#1d2a24" />
          <circle cx="55" cy={hy - 2} r="1.6" fill="#1d2a24" />
          <path d={`M50 ${hy + 1} l10 2 l-10 2 z`} fill="#f08a24" />
        </>
      )}
      {hat && head > 0 && (
        <g>
          <rect x="38" y={hy - head - 4} width="24" height="4" rx="1" fill="#1d2a24" />
          <rect x="42" y={hy - head - 18} width="16" height="15" rx="1" fill="#1d2a24" />
          <rect x="42" y={hy - head - 8} width="16" height="3" fill="#c42b3a" />
        </g>
      )}
    </svg>
  )
}

/** A party balloon that inflates with each tap, in the player's colour (Balloon Blowout). */
function Balloon({ size, color, wobbling }: { size: number; color: string; wobbling?: boolean }) {
  const s = Math.max(0, Math.min(1.15, size / 160))
  const rx = 8 + 34 * s
  const ry = rx * 1.18
  const knot = 142
  const cy = knot - ry
  return (
    <svg viewBox="0 0 100 200" className={`snowman balloon-art${wobbling ? ' snowman--melt' : ''}`} aria-hidden="true">
      <ellipse cx="50" cy="197" rx={rx * 0.7} ry="3" fill="rgb(0 0 0 / 0.25)" />
      <path d={`M50 ${knot + 4} q -6 14 0 26 t 0 24`} fill="none" stroke="rgb(255 255 255 / 0.7)" strokeWidth="1.2" />
      <ellipse cx="50" cy={cy} rx={rx} ry={ry} fill={color} stroke="rgb(0 0 0 / 0.18)" strokeWidth="1.5" />
      <ellipse cx={50 - rx * 0.38} cy={cy - ry * 0.4} rx={rx * 0.16} ry={ry * 0.24} fill="rgb(255 255 255 / 0.45)" transform={`rotate(-20 ${50 - rx * 0.38} ${cy - ry * 0.4})`} />
      <path d={`M46 ${knot + 5} L50 ${knot - 1} L54 ${knot + 5} z`} fill={color} stroke="rgb(0 0 0 / 0.18)" strokeWidth="1" />
    </svg>
  )
}

function Host({ view, round }: HostGameProps) {
  const w = useWords()
  const balloon = view.game?.art === 'balloon'
  const left = useCountdown(view.phase === 'countdown' ? view.phaseEndsAt : 0)
  if (!round?.lanes) return null
  const lanes: { player: Who; size: number; melted: number }[] = round.lanes
  const results: { playerId: string; size: number; points: number }[] = round.results ?? []
  return (
    <div className={`snowfield${round.sunOut ? ' snowfield--sun' : ''}${balloon ? ' snowfield--balloon' : ''}`}>
      <p className="counter">Heat <strong>{round.heat}</strong> of {round.heats} — {round.heat === 1 ? w('blowHeat1') : w('blowHeatN')}</p>
      {round.sunOut && <div className="sun" role="alert"><span aria-hidden="true">{w('blowHazardIcon')}</span> {w('blowHazard')}</div>}
      {view.phase === 'countdown' && <div className="bigcount" aria-live="assertive">{Math.max(1, Math.ceil(left - 0.5))}</div>}
      <ol className="lanes">
        {lanes.map((l) => {
          const r = results.find((x) => x.playerId === l.player.id)
          return (
            <li key={l.player.id} className="lane">
              {balloon ? <Balloon size={l.size} color={avatarOf(l.player.avatar).color} wobbling={round.sunOut} /> : <Snowman size={l.size} melting={round.sunOut} />}
              <Avatar id={l.player.avatar} size={44} />
              <span className="lane__name">{l.player.name}</span>
              <span className="lane__size">{l.size}</span>
              {r && r.points > 0 && <span className="lane__pts">{pts(r.points)}</span>}
            </li>
          )
        })}
      </ol>
    </div>
  )
}

function Player({ view, round, act }: PlayerGameProps) {
  const w = useWords()
  const balloon = view.game?.art === 'balloon'
  const pending = useRef(0)
  const [local, setLocal] = useState(0)
  const rolling = view.phase === 'roll'

  useEffect(() => {
    if (!rolling) return
    const id = setInterval(() => {
      if (pending.current > 0) { act('tap', { n: Math.min(pending.current, 30) }); pending.current = 0 }
    }, 100)
    return () => clearInterval(id)
  }, [rolling, act])

  useEffect(() => { setLocal(0) }, [round?.size])
  useEffect(() => { if (round?.sunOut) buzz([200, 80, 200]) }, [round?.sunOut])

  if (!round) return null
  if (view.phase === 'countdown') return <Waiting icon={view.game?.icon ?? '⛄'} title={`Heat ${round.heat}: get ready…`}><p className="muted">{w('blowHowTo')}</p></Waiting>
  if (view.phase === 'heat-results') return (
    <div className="stack center">
      <p className="verdict verdict--yes">#{round.rank}</p>
      <p className="phone__score">{w('blowSize')} {round.size}{round.points > 0 && ` · ${pts(round.points)}`}</p>
      {round.melted > 0 && <p className="muted">{w('blowMelted', { n: round.melted })}</p>}
    </div>
  )

  return (
    <button
      className={`tappad${round.sunOut ? ' tappad--sun' : ''}${balloon ? ' tappad--balloon' : ''}`}
      style={balloon ? { ['--balloon' as string]: avatarOf(view.you.avatar).color } : undefined}
      onPointerDown={(e) => { e.preventDefault(); pending.current++; setLocal((n) => n + 1) }}
      onContextMenu={(e) => e.preventDefault()}
    >
      <span className="tappad__label">{round.sunOut ? w('blowStop') : 'TAP TAP TAP!'}</span>
      <span className="tappad__size">{round.sunOut ? w('blowMelting') : round.size + local}</span>
    </button>
  )
}

export const SnowballShowdown: GameUi = { Host, Player, music: 0.8 }
