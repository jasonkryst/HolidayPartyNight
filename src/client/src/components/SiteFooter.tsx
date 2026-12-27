import { Link } from 'react-router-dom'

/** The small links at the bottom of the public pages: legal pages plus anything the page adds. */
export function SiteFooter({ children, version }: { children?: React.ReactNode; version?: string | null }) {
  return (
    <footer className="site-footer">
      <nav className="site-footer__links" aria-label="Site">
        {children}
        <Link to="/privacy">Privacy</Link>
        <Link to="/terms">Terms</Link>
      </nav>
      {version && <p className="site-footer__version">v{version}</p>}
    </footer>
  )
}
