import type { HubConnection } from '@microsoft/signalr'
import { useCallback, useState } from 'react'
import { Link, useParams } from 'react-router-dom'
import { Backdrop } from '../components/Backdrop'
import { TvLive, type TvReply } from '../host/TvLive'
import { saveWatch, savedWatch } from '../lib/storage'

const CODE = /^[A-Z]{4}$/
const TOKEN = /^[0-9a-f]{32}$/

/** Reads the token from the link's #fragment once, keeps it for this tab, and wipes it from the address bar. */
function takeToken(code: string): string | null {
  const fromLink = window.location.hash.slice(1)
  if (TOKEN.test(fromLink)) {
    saveWatch({ code, token: fromLink })
    window.history.replaceState(null, '', window.location.pathname)
    return fromLink
  }
  return savedWatch(code)?.token ?? null
}

/** /watch/:code#token — an extra TV that shows the party and controls nothing (issue #10). */
export function WatchPage() {
  const code = (useParams().code ?? '').toUpperCase()
  const [token] = useState(() => (CODE.test(code) ? takeToken(code) : null))
  const [gone, setGone] = useState<string | null>(token ? null : "This screen needs the link from the TV's “Add a screen” button.")

  const join = useCallback(async (conn: HubConnection) => {
    const reply = await conn.invoke<TvReply>('JoinAsWatcher', code, token)
    if (!reply.ok) { saveWatch(null); setGone(reply.error ?? 'That party has ended.') }
    return reply
  }, [code, token])

  if (gone || !token) {
    return (
      <div className="hostgate">
        <Backdrop />
        <div className="hostgate__card">
          <h1>Watch screen</h1>
          <p role="alert">{gone}</p>
          <Link className="key key--ghost key--block" to="/">Home</Link>
        </div>
      </div>
    )
  }
  return <TvLive code={code} join={join} readOnly />
}
