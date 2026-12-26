import { Component, type ErrorInfo, type ReactNode } from 'react'
import { reportClient } from '../lib/clientLog'

/**
 * Catches a crash while drawing a screen: shows a friendly "reload" card instead of a blank page,
 * and reports the error to the server log. Rejoining is safe: phones and TVs pick up where they were.
 */
export class ErrorBoundary extends Component<{ children: ReactNode }, { failed: boolean }> {
  state = { failed: false }

  static getDerivedStateFromError() {
    return { failed: true }
  }

  componentDidCatch(error: Error, info: ErrorInfo) {
    reportClient('render', error.message, { stack: `${error.stack ?? ''}\n--- component stack ---${info.componentStack ?? ''}` })
  }

  render() {
    if (!this.state.failed) return this.props.children
    return (
      <main className="crash" role="alert">
        <p className="crash__icon" aria-hidden="true">🙈</p>
        <h1>Oops, this screen tripped over</h1>
        <p className="muted">Reloading puts you right back in the party.</p>
        <button type="button" className="key key--gilt" onClick={() => window.location.reload()}>Reload</button>
      </main>
    )
  }
}
