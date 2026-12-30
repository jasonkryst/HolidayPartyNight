import type { HubConnection } from '@microsoft/signalr'
import { track } from '../lib/analytics'
import { useCallback, useEffect, useState } from 'react'
import { Backdrop } from '../components/Backdrop'
import { TvLive, type TvReply } from '../host/TvLive'
import { api } from '../lib/api'
import { registerAvatars } from '../lib/avatars'
import { unlockAudio } from '../lib/sound'
import { saveHost, savedHost, type SavedHost } from '../lib/storage'
import type { AppConfig } from '../lib/types'
import { setEdition, useWords } from '../lib/edition'

/** /host — the TV. Start a party (with PIN if required), then show the stage. */
export function HostPage() {
  const [host, setHost] = useState<SavedHost | null>(savedHost())
  const [message, setMessage] = useState<string | null>(null)

  if (!host) return <HostGate message={message} onCreated={(h) => { saveHost(h); setHost(h); setMessage(null) }} />
  return (
    <HostLive
      host={host}
      onGone={(msg) => { saveHost(null); setHost(null); setMessage(msg) }}
    />
  )
}

function HostGate({ message, onCreated }: { message: string | null; onCreated: (h: SavedHost) => void }) {
  const [config, setConfig] = useState<AppConfig | null>(null)
  const [pin, setPin] = useState('')
  const [error, setError] = useState<string | null>(message)
  const [busy, setBusy] = useState(false)
  const w = useWords()
  useEffect(() => { api<AppConfig>('/api/config').then((c) => { registerAvatars(c.avatarArt); setEdition(c.edition); setConfig(c) }).catch((e) => setError(e.message)) }, [])

  const start = async () => {
    unlockAudio() // this click is our one chance to enable sound on the TV
    setBusy(true)
    setError(null)
    try {
      const r = await api<{ code: string; hostToken: string }>('/api/rooms', { method: 'POST', json: { pin } })
      onCreated({ code: r.code, hostToken: r.hostToken })
      track('party_created')
      document.documentElement.requestFullscreen?.().catch(() => {})
    } catch (e) {
      setError(e instanceof Error ? e.message : 'Could not start a party.')
    } finally {
      setBusy(false)
    }
  }

  return (
    <div className="hostgate">
      <Backdrop />
      <div className="hostgate__card">
        <h1>{w('titleTop')}<br />{w('titleBottom')}</h1>
        <p>Put this screen where everyone can see it, turn the sound up, and start the party.</p>
        <form onSubmit={(e) => { e.preventDefault(); void start() }}>
          {config?.hostPinRequired && (
            <div className="field">
              <label htmlFor="pin">Host PIN</label>
              <input id="pin" className="input" type="password" inputMode="numeric" autoComplete="off" value={pin} onChange={(e) => setPin(e.target.value)} autoFocus />
            </div>
          )}
          {error && <p className="error" role="alert">{error}</p>}
          <button className="key key--gilt key--block" disabled={busy || !config}>Start a party</button>
        </form>
      </div>
    </div>
  )
}

function HostLive({ host, onGone }: { host: SavedHost; onGone: (msg: string) => void }) {
  const [watchToken, setWatchToken] = useState<string | null>(null)
  const join = useCallback(async (conn: HubConnection) => {
    const reply = await conn.invoke<TvReply>('JoinAsHost', host.code, host.hostToken)
    if (!reply.ok) onGone(reply.error ?? 'That party has ended.')
    else if (typeof reply.watchToken === 'string') setWatchToken(reply.watchToken)
    return reply
  }, [host.code, host.hostToken, onGone])
  // The token rides in the #fragment: browsers never send it to the server, so it stays out of logs and Referer headers.
  const watchUrl = watchToken ? `${window.location.origin}/watch/${host.code}#${watchToken}` : null
  return <TvLive code={host.code} join={join} watchUrl={watchUrl} onLeave={() => onGone('Party closed. Start a new one any time!')} />
}
