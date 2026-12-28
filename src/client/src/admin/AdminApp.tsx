import { useEffect, useRef, useState } from 'react'
import { Link, NavLink, Navigate, Route, Routes, useLocation } from 'react-router-dom'
import { ADMIN_SIGNED_OUT, api, ApiError } from '../lib/api'
import { ContentAdmin } from './ContentAdmin'
import { EditionsAdmin } from './EditionsAdmin'
import { GameRulesAdmin } from './GameRulesAdmin'
import { GamesAdmin } from './GamesAdmin'
import { LogsAdmin } from './LogsAdmin'
import { CodeField } from './TwoStep'
import { RoomsAdmin, SettingsAdmin, UsersAdmin } from './OtherAdmin'

const NAV: [string, string, string][] = [
  ['content', '❓', 'Questions'],
  ['editions', '🎨', 'Editions'],
  ['rules', '⚙️', 'Game rules'],
  ['games', '📜', 'History'],
  ['rooms', '📺', 'Live parties'],
  ['logs', '📋', 'Logs'],
  ['users', '👥', 'Admins'],
  ['settings', '🔒', 'Settings'],
]

export default function AdminApp() {
  const [me, setMe] = useState<string | null | undefined>(undefined)
  useEffect(() => {
    api<{ username: string }>('/api/admin/me').then((r) => setMe(r.username)).catch(() => setMe(null))
    // Removed, or the password changed on another device: back to the sign-in page.
    const out = () => setMe(null)
    window.addEventListener(ADMIN_SIGNED_OUT, out)
    return () => window.removeEventListener(ADMIN_SIGNED_OUT, out)
  }, [])

  const { pathname } = useLocation()
  const nav = useRef<HTMLElement>(null)
  const menu = useRef<HTMLDetailsElement>(null)
  // Keep the current tab in view on phones (the tab row scrolls sideways), and close the account menu on navigation.
  useEffect(() => {
    nav.current?.querySelector<HTMLElement>('a.active')?.scrollIntoView({ block: 'nearest', inline: 'center' })
    menu.current?.removeAttribute('open')
  }, [pathname, me])
  useEffect(() => {
    // Any open admin pop-up menu (account, "More") closes when you tap elsewhere.
    const close = (e: PointerEvent) => {
      for (const d of document.querySelectorAll<HTMLDetailsElement>('details.admin__me[open], details.admin__more[open]'))
        if (!d.contains(e.target as Node)) d.removeAttribute('open')
    }
    document.addEventListener('pointerdown', close)
    return () => document.removeEventListener('pointerdown', close)
  }, [])

  if (me === undefined) return <div className="admin"><p className="admin__loading">Loading…</p></div>
  if (me === null) return <Login onIn={setMe} />

  return (
    <div className="admin">
      <header className="admin__bar">
        <Link to="/" className="admin__brand" title="Back to the party"><span aria-hidden="true">🎉</span> Party Night <small>admin</small></Link>
        <nav className="admin__nav" aria-label="Admin sections" ref={nav}>
          {NAV.map(([to, icon, label]) => (
            <NavLink key={to} to={`/admin/${to}`}>
              <span aria-hidden="true">{icon}</span> {label}
            </NavLink>
          ))}
        </nav>
        <details className="admin__me" ref={menu}>
          <summary aria-label={`Signed in as ${me}`} title={me}>{me.slice(0, 1).toUpperCase()}</summary>
          <div className="admin__menu">
            <p className="muted small">Signed in as</p>
            <p className="admin__menuname">{me}</p>
            <button className="key key--ghost key--small key--block" onClick={async () => { await api('/api/admin/logout', { method: 'POST' }); setMe(null) }}>Log out</button>
          </div>
        </details>
      </header>
      <main className="admin__main">
        <Routes>
          <Route path="content" element={<ContentAdmin />} />
          <Route path="editions" element={<EditionsAdmin />} />
          <Route path="rules" element={<GameRulesAdmin />} />
          <Route path="games" element={<GamesAdmin />} />
          <Route path="rooms" element={<RoomsAdmin />} />
          <Route path="logs" element={<LogsAdmin />} />
          <Route path="users" element={<UsersAdmin me={me} />} />
          <Route path="settings" element={<SettingsAdmin />} />
          <Route path="*" element={<Navigate to="/admin/content" replace />} />
        </Routes>
      </main>
    </div>
  )
}

function Login({ onIn }: { onIn: (u: string) => void }) {
  const [username, setUsername] = useState('')
  const [password, setPassword] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [step, setStep] = useState<'password' | 'code'>('password')
  if (step === 'code') return <LoginCode onIn={onIn} onRestart={(why) => { setPassword(''); setError(why); setStep('password') }} />
  return (
    <div className="admin admin--login">
      <form className="admin__login" onSubmit={async (e) => {
        e.preventDefault()
        setError(null)
        try {
          const r = await api<{ username: string; codeRequired?: boolean }>('/api/admin/login', { method: 'POST', json: { username, password } })
          if (r.codeRequired) setStep('code')
          else onIn(r.username)
        } catch (err) {
          setError(err instanceof ApiError ? err.message : 'Could not log in.')
        }
      }}>
        <h1>Admin login</h1>
        <div className="field"><label htmlFor="u">Username</label><input id="u" className="input" autoComplete="username" value={username} onChange={(e) => setUsername(e.target.value)} autoFocus /></div>
        <div className="field"><label htmlFor="p">Password</label><input id="p" className="input" type="password" autoComplete="current-password" value={password} onChange={(e) => setPassword(e.target.value)} /></div>
        {error && <p className="error" role="alert">{error}</p>}
        <button className="key key--gilt key--block">Log in</button>
        <Link to="/">Back to the party</Link>
      </form>
    </div>
  )
}

/** The second step: a code from the authenticator app, or a recovery code. */
function LoginCode({ onIn, onRestart }: { onIn: (u: string) => void; onRestart: (why: string | null) => void }) {
  const [code, setCode] = useState('')
  const [recovery, setRecovery] = useState(false)
  const [error, setError] = useState<string | null>(null)
  return (
    <div className="admin admin--login">
      <form className="admin__login" onSubmit={async (e) => {
        e.preventDefault()
        setError(null)
        try {
          onIn((await api<{ username: string }>('/api/admin/login/code', { method: 'POST', json: { code } })).username)
        } catch (err) {
          if (err instanceof ApiError && err.status === 410) return onRestart(err.message)
          setError(err instanceof ApiError ? err.message : 'Could not log in.')
          setCode('')
        }
      }}>
        <h1>Enter your code</h1>
        <p>{recovery ? 'Type one of the recovery codes you saved. It works once.' : 'Open your authenticator app and type the 6-digit code.'}</p>
        <CodeField key={String(recovery)} id="code" label={recovery ? 'Recovery code' : 'Code'} recovery={recovery} value={code} onChange={setCode} autoFocus />
        {error && <p className="error" role="alert">{error}</p>}
        <button className="key key--gilt key--block" disabled={!code.trim()}>Log in</button>
        <button type="button" className="key key--ghost key--block" onClick={() => { setRecovery(!recovery); setCode(''); setError(null) }}>{recovery ? 'Use the app instead' : 'Use a recovery code'}</button>
        <button type="button" className="key key--ghost key--block" onClick={() => onRestart(null)}>Start over</button>
      </form>
    </div>
  )
}
