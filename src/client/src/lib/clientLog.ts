// Reports crashes and connection problems to the server (POST /api/client-log), so they show up in
// the server log and Admin → Logs. Sends no names or typed text: only the error, the page path and
// the kind of device. Deduplicated and capped per page load; anything that can't be sent while
// offline is queued and sent once the connection is back.

type Kind = 'error' | 'rejection' | 'render' | 'connection' | 'reconnected'
interface Report { kind: Kind; message?: string; stack?: string; page: string; device: string; seconds?: number }

const MAX_PER_LOAD = 25
const REPEAT_WINDOW_MS = 60_000
let sent = 0
const lastSeen = new Map<string, number>()
const queue: Report[] = []

/** Which screen this is, for the log line: TV, phone, admin or home. */
function device(): string {
  const p = window.location.pathname
  if (p.startsWith('/host') || p.startsWith('/tv')) return 'TV'
  if (p.startsWith('/join')) return 'Phone'
  if (p.startsWith('/admin')) return 'Admin'
  return 'Browser'
}

/** The path with room codes masked, e.g. /join/ABCD → /join/····. */
function page(): string {
  return window.location.pathname.replace(/\/join\/[A-Za-z]{4}\b/, '/join/····').slice(0, 120)
}

async function post(r: Report): Promise<boolean> {
  try {
    const res = await fetch('/api/client-log', { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(r), keepalive: true })
    return res.ok || res.status === 429 // rate-limited: drop it, don't retry
  } catch {
    return false
  }
}

export function reportClient(kind: Kind, message?: string, extra: { stack?: string; seconds?: number } = {}) {
  if (sent >= MAX_PER_LOAD) return
  const key = `${kind}:${message ?? ''}`
  const now = Date.now()
  if ((lastSeen.get(key) ?? 0) > now - REPEAT_WINDOW_MS) return
  lastSeen.set(key, now)
  sent++
  const r: Report = { kind, message: message?.slice(0, 500), stack: extra.stack?.slice(0, 1500), seconds: extra.seconds, page: page(), device: device() }
  void post(r).then((ok) => { if (!ok && queue.length < 10) queue.push(r) })
}

/** Send anything queued while offline (called when the connection comes back). */
export function flushClientLog() {
  const pending = queue.splice(0)
  for (const r of pending) void post(r)
}

/** Catch errors nothing else handled. Call once at startup. */
export function installClientLogging() {
  window.addEventListener('error', (e) => {
    // Resource load errors (an image or script failing) have no message; skip them.
    if (!e.message) return
    reportClient('error', e.message, { stack: e.error instanceof Error ? e.error.stack : `${e.filename}:${e.lineno}:${e.colno}` })
  })
  window.addEventListener('unhandledrejection', (e) => {
    const reason = e.reason
    reportClient('rejection', reason instanceof Error ? reason.message : String(reason), { stack: reason instanceof Error ? reason.stack : undefined })
  })
  window.addEventListener('online', flushClientLog)
}
