import { useState } from 'react'
import { savedFacts, saveFacts } from '../lib/storage'
import type { FamilyFact, FamilyFactsState } from '../lib/types'

const EMPTY: FamilyFact = { question: '', answer: '', wrong1: '', wrong2: '' }

/**
 * Host only, at a Reunion: the family facts for the Family Tree quiz. Every change saves the whole list
 * to the party, and a copy to this phone, so facts can be written days early and loaded again.
 */
export function FamilyFacts({ state, command }: { state: FamilyFactsState; command: (cmd: string, data?: unknown) => Promise<string | null | undefined> }) {
  const [draft, setDraft] = useState(EMPTY)
  /** The fact being changed; null = adding a new one. */
  const [editing, setEditing] = useState<number | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  const [stored, setStored] = useState(savedFacts)

  if (!state.facts) {
    return <p className="muted small">🌳 {state.by} added {state.count} family {state.count === 1 ? 'fact' : 'facts'} for the Family Tree quiz. Only their phone can see them.</p>
  }
  const facts = state.facts

  const save = async (next: FamilyFact[]) => {
    setBusy(true)
    // null = saved, a string = refused, undefined = no connection: keep what they typed.
    const reply = await command('familyFacts', { facts: next })
    const err = reply === undefined ? 'Not saved: this phone lost its connection. Try again in a moment.' : reply
    setBusy(false)
    setError(err)
    if (err) return false
    saveFacts(next)
    setStored(next)
    setDraft(EMPTY)
    setEditing(null)
    return true
  }

  // Saved on this phone but not in this party: load or delete them first, so a new fact can't overwrite the copy.
  if (facts.length === 0 && stored.length > 0) {
    return (
      <fieldset className="facts">
        <legend>🌳 Family facts</legend>
        {error && <p className="error" role="alert">{error}</p>}
        <p className="muted small">You have {stored.length} saved on this phone from last time.</p>
        <button type="button" className="key key--gilt key--small" disabled={busy} onClick={() => void save(stored)}>Use my {stored.length} saved {stored.length === 1 ? 'fact' : 'facts'}</button>
        <button type="button" className="linkish" onClick={() => { if (confirm('Delete the family facts saved on this phone?')) { saveFacts([]); setStored([]) } }}>Delete them and start again</button>
      </fieldset>
    )
  }

  const field = (key: keyof FamilyFact, label: string, placeholder: string, max: number) => (
    <label className="field">
      <span>{label}</span>
      <input className="input" value={draft[key]} maxLength={max} placeholder={placeholder} autoComplete="off" onChange={(e) => setDraft({ ...draft, [key]: e.target.value })} />
    </label>
  )
  const ready = Object.values(draft).every((v) => v.trim())
  const missing = state.min - facts.length

  return (
    <fieldset className="facts">
      <legend>🌳 Family facts ({facts.length} of {state.max})</legend>
      <p className="muted small">
        Questions about your family, for the Family Tree quiz. Only your phone can see them until they're asked, and it keeps a copy.
        {missing > 0 ? ` Add ${missing} more to play it.` : ' You\'re the quizmaster: you score when they get it right!'}
      </p>
      {facts.length > 0 && (
        <ol className="facts__list">
          {facts.map((f, i) => (
            <li key={i}>
              <span className="grow"><strong>{f.question}</strong><small>✓ {f.answer}</small></span>
              <button type="button" className="chip" aria-label={`Edit fact ${i + 1}`} disabled={busy} onClick={() => { setEditing(i); setDraft(f); setError(null) }}>✏️</button>
              <button type="button" className="chip" aria-label={`Delete fact ${i + 1}`} disabled={busy} onClick={() => { if (confirm('Delete this fact?')) void save(facts.filter((_, j) => j !== i)) }}>🗑️</button>
            </li>
          ))}
        </ol>
      )}
      {(editing !== null || facts.length < state.max) && (
        <div className="facts__form">
          {error && <p className="error" role="alert">{error}</p>}
          {field('question', 'Question', 'Where did Grandma and Grandpa meet?', state.maxQuestion)}
          {field('answer', 'Right answer', 'At a dance', state.maxAnswer)}
          {field('wrong1', 'Wrong answer', 'On a train', state.maxAnswer)}
          {field('wrong2', 'Another wrong answer', 'At school', state.maxAnswer)}
          <div className="row">
            <button type="button" className="key key--gilt key--small" disabled={!ready || busy} onClick={() => void save(editing === null ? [...facts, draft] : facts.map((f, i) => (i === editing ? draft : f)))}>
              {editing === null ? 'Add this fact' : 'Save changes'}
            </button>
            {editing !== null && <button type="button" className="key key--ghost key--small" onClick={() => { setEditing(null); setDraft(EMPTY); setError(null) }}>Cancel</button>}
          </div>
        </div>
      )}
    </fieldset>
  )
}
