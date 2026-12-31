import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import { App } from './App'
import { ErrorBoundary } from './components/ErrorBoundary'
import { installClientLogging } from './lib/clientLog'
import './styles/tokens.css'
import './styles/base.css'
import './styles/components.css'
import './styles/pages.css'
import './styles/tv.css'
import './styles/phone.css'
import './styles/games.css'
import './styles/admin.css'
import './styles/short-phone.css'
import './styles/editions.css'
import './styles/daylight.css'
import './styles/certificate.css'

installClientLogging()

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <ErrorBoundary>
      <App />
    </ErrorBoundary>
  </StrictMode>,
)
