import { lazy, Suspense, useEffect } from 'react'
import { BrowserRouter, Navigate, Route, Routes, useLocation } from 'react-router-dom'
import { trackPage } from './lib/analytics'
import { HallOfFame } from './pages/HallOfFame'
import { Home } from './pages/Home'
import { HostPage } from './pages/HostPage'
import { WatchPage } from './pages/WatchPage'
import { JoinPage } from './pages/JoinPage'
import { TvPreview } from './pages/TvPreview'
import { PrivacyPage, TermsPage } from './pages/Legal'

// Admin is only for a few people: keep it out of the phones' download.
const AdminApp = lazy(() => import('./admin/AdminApp'))

/** One GA page view per route change (no-op unless GA_MEASUREMENT_ID is set). */
function PageViews() {
  const { pathname } = useLocation()
  useEffect(() => { trackPage(pathname) }, [pathname])
  return null
}

export function App() {
  return (
    <BrowserRouter>
      <PageViews />
      <Routes>
        <Route path="/" element={<Home />} />
        <Route path="/join/:code" element={<JoinPage />} />
        <Route path="/join" element={<Navigate to="/" replace />} />
        <Route path="/host" element={<HostPage />} />
        <Route path="/watch/:code" element={<WatchPage />} />
        <Route path="/hall-of-fame" element={<HallOfFame />} />
        <Route path="/privacy" element={<PrivacyPage />} />
        <Route path="/terms" element={<TermsPage />} />
        <Route path="/tv-preview" element={<TvPreview />} />
        <Route path="/admin/*" element={<Suspense fallback={null}><AdminApp /></Suspense>} />
        <Route path="*" element={<Navigate to="/" replace />} />
      </Routes>
    </BrowserRouter>
  )
}
