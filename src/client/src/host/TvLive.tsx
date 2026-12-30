import type { HubConnection } from '@microsoft/signalr'
import { useCallback, useEffect, useRef, useState } from 'react'
import { ReactionLayer } from '../components/Reactions'
import { ConnectionPill } from '../components/ConnectionPill'
import { Backdrop } from '../components/Backdrop'
import { HostStage } from './HostStage'
import { emit } from '../lib/bus'
import { useRoomHub, type JoinReply } from '../lib/hub'
import { playCue, unlockAudio } from '../lib/sound'
import type { HostView, RoomEvent } from '../lib/types'
import { useEdition, useWords } from '../lib/edition'
import { useDaylight } from '../lib/daylight'
import { useWakeLock } from '../lib/wakeLock'

export type TvReply = JoinReply<HostView> & { strokes?: unknown; watchToken?: string }

interface Props {
  code: string
  /** Joins the hub as the TV or as a watch screen. A failed reply ends the screen (onGone). */
  join: (conn: HubConnection) => Promise<TvReply>
  /** A watch screen: shows the party, controls nothing. */
  readOnly?: boolean
  /** The TV's link for extra screens (never given to a watch screen). */
  watchUrl?: string | null
  onLeave?: () => void
}

/** A live TV stage: the main TV (/host) or an extra watch-only screen (/watch). */
export function TvLive({ code, join, readOnly = false, watchUrl, onLeave }: Props) {
  const [needsTap, setNeedsTap] = useState(true)
  const joinAndRestore = useCallback(async (conn: HubConnection) => {
    const reply = await join(conn)
    if (reply.ok && reply.strokes) emit('draw:replace', reply.strokes)
    return reply
  }, [join])

  const onEvents = useCallback((events: RoomEvent[]) => {
    for (const e of events) {
      if (e.name === 'cue') playCue(String(e.payload))
      else emit(e.name, e.payload)
    }
  }, [])

  const { view, status, invoke, send } = useRoomHub<HostView>({ enabled: true, key: code, join: joinAndRestore, onEvents })
  const edition = useEdition(view?.edition)
  const w = useWords()
  const daylight = useDaylight()
  // The TV (or watch screen) stays awake for as long as the party is open on it (#63).
  useWakeLock(true)
  const query = useCallback(<T,>(what: string) => what === 'strokes' ? invoke<T>('GetStrokes') : Promise.resolve(undefined), [invoke])

  // After a refresh the browser blocks audio until someone clicks once.
  useEffect(() => {
    const unlock = () => { unlockAudio(); setNeedsTap(false) }
    window.addEventListener('pointerdown', unlock, { once: true })
    window.addEventListener('keydown', unlock, { once: true })
    return () => { window.removeEventListener('pointerdown', unlock); window.removeEventListener('keydown', unlock) }
  }, [])

  // Chime when someone new hangs their ornament.
  const count = view?.players.length ?? 0
  const lastCount = useRef(count)
  useEffect(() => { if (count > lastCount.current) playCue('join'); lastCount.current = count }, [count])

  return (
    <>
      <Backdrop />
      {view && edition
        ? <HostStage view={view} query={query} readOnly={readOnly} watchUrl={watchUrl} daylight={daylight} onNext={() => { if (!readOnly) send('HostAdvance') }} onLeave={onLeave ?? (() => {})} />
        : <div className="hostgate"><div className="hostgate__card"><h1>{w('tvLoading')}</h1></div></div>}
      {needsTap && view && <div className="conn" style={{ background: 'var(--pine-deep)' }}>Click anywhere to turn on sound</div>}
      <ReactionLayer />
      <ConnectionPill status={status} />
    </>
  )
}
