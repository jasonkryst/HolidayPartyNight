import { useEffect, useState, type FormEvent } from 'react'
import { QrCode } from '../components/QrCode'
import { api } from '../lib/api'

export function CodeField({ id, label, value, onChange, recovery = false, autoFocus }: { id: string; label: string; value: string; onChange: (v: string) => void; recovery?: boolean; autoFocus?: boolean }) {
  return (
    <div className="field">
      <label htmlFor={id}>{label}</label>
      <input id={id} className="input" value={value} onChange={(e) => onChange(e.target.value)} autoFocus={autoFocus}
        autoComplete={recovery ? 'off' : 'one-time-code'} inputMode={recovery ? 'text' : 'numeric'} autoCapitalize="characters" spellCheck={false} maxLength={30} />
    </div>
  )
}

type Setup = { secret: string; uri: string }
type Change = 'recovery-codes' | 'disable'

/** Turning two-step sign-in on or off for your own account. */
export function TwoStep({ onChange }: { onChange: () => Promise<unknown> }) {
  const [status, setStatus] = useState<{ enabled: boolean; recoveryCodesLeft: number } | null>(null)
  const [setup, setSetup] = useState<Setup | null>(null)
  const [change, setChange] = useState<Change | null>(null)
  const [codes, setCodes] = useState<string[] | null>(null)
  const [password, setPassword] = useState('')
  const [code, setCode] = useState('')
  const [error, setError] = useState<string | null>(null)
  const load = () => api<NonNullable<typeof status>>('/api/admin/mfa').then(setStatus)
  useEffect(() => { void load().catch(() => {}) }, [])

  const reset = () => { setSetup(null); setChange(null); setPassword(''); setCode(''); setError(null) }
  const submit = (fn: () => Promise<void>) => async (e: FormEvent) => {
    e.preventDefault()
    setError(null)
    try { await fn() } catch (err) { setCode(''); setError(err instanceof Error ? err.message : 'Failed.') }
  }
  const done = async (recoveryCodes: string[] | null) => { reset(); setCodes(recoveryCodes); await Promise.all([load(), onChange()]) }

  const start = submit(async () => { setSetup(await api<Setup>('/api/admin/mfa/setup', { method: 'POST', json: { password } })); setPassword('') })
  const confirmSetup = submit(async () => done((await api<{ recoveryCodes: string[] }>('/api/admin/mfa/confirm', { method: 'POST', json: { code } })).recoveryCodes))
  const apply = submit(async () => {
    const r = await api<{ recoveryCodes: string[] } | undefined>(`/api/admin/mfa/${change}`, { method: 'POST', json: { password, code } })
    await done(r?.recoveryCodes ?? null)
  })

  if (!status) return null
  const problem = error && <p className="error" role="alert">{error}</p>
  const passwordField = <div className="field"><label htmlFor="tp">Your password</label><input id="tp" className="input" type="password" autoComplete="current-password" value={password} onChange={(e) => setPassword(e.target.value)} /></div>
  const cancel = <button type="button" className="key key--ghost key--small" onClick={reset}>Cancel</button>

  if (codes) return (
    <section className="admin__form" aria-labelledby="two-step">
      <h2 id="two-step">Save your recovery codes</h2>
      <p>If you lose your phone, each of these signs you in once. <strong>They won't be shown again.</strong> Keep them somewhere safe, away from your phone.</p>
      <ul className="admin__codes">{codes.map((c) => <li key={c}><code>{c}</code></li>)}</ul>
      <div className="row">
        <button type="button" className="key key--ghost key--small" onClick={() => void navigator.clipboard?.writeText(codes.join('\n')).catch(() => {})}>Copy</button>
        <button type="button" className="key key--gilt key--small" onClick={() => setCodes(null)}>I've saved them</button>
      </div>
    </section>
  )
  if (setup) return (
    <form className="admin__form" onSubmit={confirmSetup} aria-labelledby="two-step">
      <h2 id="two-step">Set up two-step sign-in</h2>
      <p>Scan this with an authenticator app, such as Google Authenticator, Microsoft Authenticator or 1Password.</p>
      <QrCode text={setup.uri} size={200} label="QR code for your authenticator app" />
      <p>Can't scan? Type this key into the app: <code className="admin__secret">{setup.secret.match(/.{1,4}/g)!.join(' ')}</code></p>
      <CodeField id="tc" label="The 6-digit code the app shows" value={code} onChange={setCode} />
      {problem}
      <div className="row"><button className="key key--gilt key--small" disabled={!code.trim()}>Turn it on</button>{cancel}</div>
    </form>
  )
  if (!status.enabled) return (
    <form className="admin__form" onSubmit={start} aria-labelledby="two-step">
      <h2 id="two-step">Two-step sign-in</h2>
      <p>It's <strong>off</strong>. Turn it on to ask for a code from your phone after your password, so a stolen password isn't enough. It signs you out on your other devices.</p>
      {passwordField}
      {problem}
      <button className="key key--gilt key--small" disabled={!password}>Set it up</button>
    </form>
  )
  if (change) return (
    <form className="admin__form" onSubmit={apply} aria-labelledby="two-step">
      <h2 id="two-step">{change === 'disable' ? 'Turn off two-step sign-in' : 'Make new recovery codes'}</h2>
      <p>{change === 'disable' ? 'After this, your password alone signs you in.' : 'Your old recovery codes stop working.'}</p>
      {passwordField}
      <CodeField id="tc" label="A code from your app, or a recovery code" recovery value={code} onChange={setCode} />
      {problem}
      <div className="row"><button className="key key--gilt key--small" disabled={!password || !code.trim()}>{change === 'disable' ? 'Turn it off' : 'Make new codes'}</button>{cancel}</div>
    </form>
  )
  return (
    <section className="admin__form" aria-labelledby="two-step">
      <h2 id="two-step">Two-step sign-in</h2>
      <p>It's <strong>on</strong>. You have {status.recoveryCodesLeft} recovery {status.recoveryCodesLeft === 1 ? 'code' : 'codes'} left{status.recoveryCodesLeft < 3 && ': make new ones soon'}.</p>
      <div className="row">
        <button type="button" className="key key--ghost key--small" onClick={() => setChange('recovery-codes')}>New recovery codes</button>
        <button type="button" className="key key--ghost key--small" onClick={() => setChange('disable')}>Turn off</button>
      </div>
    </section>
  )
}
