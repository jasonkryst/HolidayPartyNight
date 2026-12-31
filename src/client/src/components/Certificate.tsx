import { useEffect, useId, useState } from 'react'
import { createPortal } from 'react-dom'

/** What goes on an award certificate (#239). */
export interface CertificateData {
  icon: string
  title: string
  why: string
  /** The name they played under at that party. */
  name: string
  /** The edition's label and emoji, e.g. "Christmas" and 🎄. */
  edition: string
  emoji: string
  year: number
}

const ONE_AT_A_TIME = 'np-certificate'

/**
 * A button that prints one award certificate. The certificate is drawn outside the app (a portal on <body>)
 * and only shows when printing: the print styles hide the app and show it alone, one page, A4 or US Letter.
 */
export function PrintCertificate({ cert, label = '🖨️ Print my certificate', className = 'key key--ghost key--small' }: { cert: CertificateData; label?: string; className?: string }) {
  // Each click asks for one print. The certificate stays in the page (it's invisible on screen) until the
  // browser says printing is done: some browsers don't wait for the print dialog, so removing it sooner
  // could print a blank page.
  const me = useId()
  const [asks, setAsks] = useState(0)
  const [shown, setShown] = useState(false)
  useEffect(() => {
    if (asks === 0) return
    const id = requestAnimationFrame(() => window.print())
    return () => cancelAnimationFrame(id)
  }, [asks])
  useEffect(() => {
    const done = () => setShown(false)
    // Only one certificate in the page at a time, or a second print would carry both.
    const other = (e: Event) => { if ((e as CustomEvent<string>).detail !== me) setShown(false) }
    window.addEventListener('afterprint', done)
    window.addEventListener(ONE_AT_A_TIME, other)
    return () => { window.removeEventListener('afterprint', done); window.removeEventListener(ONE_AT_A_TIME, other) }
  }, [me])
  return (
    <>
      <button type="button" className={className} onClick={() => { window.dispatchEvent(new CustomEvent(ONE_AT_A_TIME, { detail: me })); setShown(true); setAsks((n) => n + 1) }} aria-label={`Print the ${cert.title} certificate`}>{label}</button>
      {shown && createPortal(<Certificate cert={cert} />, document.body)}
    </>
  )
}

export function Certificate({ cert }: { cert: CertificateData }) {
  return (
    <div className="certificate" data-testid="certificate">
      <div className="certificate__frame">
        <p className="certificate__kicker"><span aria-hidden="true">{cert.emoji}</span> {cert.edition} {cert.year}</p>
        <h1 className="certificate__heading">Certificate of Award</h1>
        <div className="certificate__icon" aria-hidden="true">{cert.icon}</div>
        <p className="certificate__title">{cert.title}</p>
        <p className="certificate__to">proudly presented to</p>
        <p className="certificate__name">{cert.name}</p>
        <p className="certificate__why">{cert.why}</p>
      </div>
    </div>
  )
}
