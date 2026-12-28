import { useEffect, useState } from 'react'
import { Link } from 'react-router-dom'
import { SiteFooter } from '../components/SiteFooter'
import { analyticsBlockedBy, setAnalyticsOptOut } from '../lib/analytics'

/** When these pages last changed in substance. Update it (and tell people) when they do. */
export const LEGAL_UPDATED = '28 December 2026'
const REPO = 'https://github.com/jasonkryst/HolidayPartyNight'

interface LegalInfo {
  operatorName: string | null
  contact: string | null
  jurisdiction: string | null
  analytics: boolean
  logRetentionDays: number
  logMaxEntries: number
  partyIdleHours: number
}

function useLegalInfo() {
  const [info, setInfo] = useState<LegalInfo | null>(null)
  useEffect(() => {
    fetch('/api/legal').then((r) => (r.ok ? r.json() : null)).then(setInfo).catch(() => setInfo(null))
  }, [])
  return info
}

const operatorOf = (i: LegalInfo | null) => i?.operatorName ?? 'the person or group who runs this site'

function Contact({ info }: { info: LegalInfo | null }) {
  const c = info?.contact
  if (!c) return <>the person who runs this site (if you came to a party, ask your host)</>
  return c.includes('@') ? <a href={`mailto:${c}`}>{c}</a> : <a href={c} rel="noopener noreferrer" target="_blank">{c}</a>
}

function retentionText(i: LegalInfo | null) {
  if (!i) return 'for as long as the site settings say'
  if (!i.logRetentionDays && !i.logMaxEntries) return 'indefinitely (this site keeps them until an admin deletes them or sets a retention period)'
  const parts = [i.logRetentionDays ? `for ${i.logRetentionDays} days` : '', i.logMaxEntries ? `up to the most recent ${i.logMaxEntries.toLocaleString()} entries` : '']
  return parts.filter(Boolean).join(', and ')
}

function LegalShell({ title, children }: { title: string; children: React.ReactNode }) {
  useEffect(() => { const t = document.title; document.title = `${title} · Holiday Party Night`; window.scrollTo(0, 0); return () => { document.title = t } }, [title])
  return (
    <div className="legal">
      <main className="legal__main">
        <p><Link to="/">← Home</Link></p>
        <h1>{title}</h1>
        <p className="muted small">Last updated {LEGAL_UPDATED}</p>
        {children}
      </main>
      <SiteFooter><Link to="/">Home</Link><Link to="/hall-of-fame">Hall of Fame</Link></SiteFooter>
    </div>
  )
}

function AnalyticsChoice({ on }: { on: boolean }) {
  const [blocked, setBlocked] = useState(analyticsBlockedBy())
  if (!on) return <p><strong>Analytics is switched off on this site</strong>, so Google Analytics never loads.</p>
  if (blocked === 'gpc' || blocked === 'dnt')
    return <p><strong>Analytics is off for you:</strong> your browser sends a {blocked === 'gpc' ? 'Global Privacy Control' : 'Do Not Track'} signal, and we honour it, so Google Analytics never loads.</p>
  return (
    <div className="legal__choice">
      <p><strong>Analytics is {blocked ? 'off' : 'on'} for you in this browser.</strong></p>
      <button type="button" className="key key--ghost key--small" onClick={() => { setAnalyticsOptOut(!blocked); setBlocked(analyticsBlockedBy()) }}>
        {blocked ? 'Turn analytics back on' : 'Turn analytics off'}
      </button>
      {!blocked ? null : <p className="muted small">Saved in this browser. If Google's script had already loaded, it stops sending now; reload to remove it entirely.</p>}
    </div>
  )
}

export function PrivacyPage() {
  const info = useLegalInfo()
  const op = operatorOf(info)
  const hours = info?.partyIdleHours ?? 8
  return (
    <LegalShell title="Privacy Policy">
      <section className="legal__summary">
        <h2>The short version</h2>
        <ul>
          <li>You play with a <strong>nickname</strong>. No accounts, emails, phone numbers or payments.</li>
          <li>What you do in a game stays in that party and is deleted when it ends.</li>
          <li><strong>Names, avatars and scores from finished games appear publicly on the <Link to="/hall-of-fame">Hall of Fame</Link>.</strong> Ask us to remove yours at any time.</li>
          <li>We don't sell your information or show ads.</li>
          <li>The only outside service is Google Analytics, and only if it's switched on. Right now it's {info ? (info.analytics ? <strong>on</strong> : <strong>off</strong>) : '…'} for this site, and you can turn it off for yourself below.</li>
        </ul>
      </section>

      <h2>Who we are</h2>
      <p>This site runs Holiday Party Night, a party game played on a TV with phones. It is run by <strong>{op}</strong>, which decides how the information described here is used (the "controller"). Contact: <Contact info={info} />.</p>

      <h2>What we collect</h2>
      <h3>When you play</h3>
      <ul>
        <li><strong>The name and avatar you choose.</strong> Please use a first name or nickname, not your full name.</li>
        <li><strong>What you do in the game</strong>: answers, drawings, votes, bets, score predictions, reactions, notes you send to other players, and any family facts you write for a quiz. These are kept in memory for the party, plus a saved copy so a server restart doesn't end it. That copy is deleted when the party ends, or after {hours} hours without activity.</li>
        <li><strong>Results</strong>: when a game is played, your name, avatar, scores and placing are saved to the game history and shown on the public Hall of Fame.</li>
        <li><strong>A random profile ID</strong> stored on your phone, so your results from different parties count as the same player. It isn't linked to an account, email or anything else about you. It's also how your phone shows your own record: your results, and how you compare with people you've been at a party with, without naming them.</li>
      </ul>
      <h3>When you host</h3>
      <p>Starting a party may need a host PIN. Your browser keeps the party's code and host key for that tab only, so the TV can reconnect.</p>
      <h3>Admins</h3>
      <p>The site's admins have a username and password. Passwords are stored only as a secure hash. Admin sign-ins, and every change an admin makes, are recorded in an audit log.</p>
      <h3>Technical information</h3>
      <ul>
        <li><strong>Server logs</strong> record events such as admin sign-ins (with IP address), refused or failed requests (with IP address), errors, parties starting and ending, and players joining or leaving (with their nickname). We keep these logs {retentionText(info)}.</li>
        <li><strong>Error reports from phones and TVs</strong>: if the game crashes or loses its connection, your device sends the error, the page and the kind of device. These reports never include names or anything you typed, and room codes are masked.</li>
      </ul>
      <p>We don't collect email addresses, phone numbers, location, contacts or payment details, and we don't ask for your real name.</p>

      <h2>Cookies and storage on your device</h2>
      <div className="legal__table">
        <table>
          <thead><tr><th>Name</th><th>What it's for</th><th>How long</th></tr></thead>
          <tbody>
            <tr><td><code>np.profile</code>, <code>np.profileId</code></td><td>Remembers your nickname, avatar and random profile ID for next time (local storage)</td><td>Until you clear it</td></tr>
            <tr><td><code>np.familyFacts</code></td><td>If you write family facts for a Reunion party, a copy so you can use them again (local storage)</td><td>Until you delete the facts or clear it</td></tr>
            <tr><td><code>np.music</code>, <code>np.sfx</code></td><td>Your sound settings (local storage)</td><td>Until you clear it</td></tr>
            <tr><td><code>np.host</code></td><td>Lets the TV reconnect to its party (session storage)</td><td>Until the tab closes</td></tr>
            <tr><td><code>np.analytics</code></td><td>Remembers that you turned analytics off (local storage)</td><td>Until you clear it</td></tr>
            <tr><td><code>northpole.admin</code></td><td>Keeps admins signed in (a cookie, for admins only)</td><td>Up to 14 days</td></tr>
            <tr><td><code>northpole.device.*</code></td><td>Remembers that an admin has signed in on this browser, so someone else's wrong passwords can't lock them out (a cookie, for admins only)</td><td>Up to a year</td></tr>
            <tr><td><code>_ga</code>, <code>_ga_*</code></td><td>Google Analytics cookies that count visits (only if analytics is on and you haven't opted out)</td><td>Up to 2 years</td></tr>
          </tbody>
        </table>
      </div>
      <p>Apart from the Google Analytics cookies, everything here is needed for the game to work.</p>

      <h2>Third-party services</h2>
      <div className="legal__table">
        <table>
          <thead><tr><th>Service</th><th>Used for</th><th>What it receives</th></tr></thead>
          <tbody>
            <tr>
              <td><strong>Google Analytics 4</strong> (Google LLC)<br /><span className="muted small">{info ? (info.analytics ? 'On for this site' : 'Off for this site') : ''}</span></td>
              <td>Counting visits and parties, to see what's used</td>
              <td>
                Pages viewed (with room codes removed). Party events with counts only: a party started, a player joined, a game started (game name, round, number of players), a party finished.
                Plus what any website visit reveals: browser, device, approximate location from the IP address, and Google's cookies.
                Never names, notes, drawings, answers or anything typed. Google Signals and ad personalisation are off.
                See <a href="https://policies.google.com/privacy" rel="noopener noreferrer" target="_blank">Google's Privacy Policy</a> and <a href="https://policies.google.com/technologies/partner-sites" rel="noopener noreferrer" target="_blank">how Google uses data from sites</a>.
              </td>
            </tr>
          </tbody>
        </table>
      </div>
      <p>There is nothing else: the fonts (Baloo 2 and Atkinson Hyperlegible) are served from this site itself, not Google Fonts, and there are no ads, social media buttons, tracking pixels or outside chat services. The site runs on the operator's own server.</p>
      <AnalyticsChoice on={info?.analytics ?? false} />
      <p className="muted small">You can also block Google Analytics everywhere with <a href="https://tools.google.com/dlpage/gaoptout" rel="noopener noreferrer" target="_blank">Google's opt-out add-on</a>, or with your browser's privacy settings.</p>

      <h2>How we use it</h2>
      <ul>
        <li>To run the game: show your name and moves to the party, keep score, and reconnect you if your phone drops.</li>
        <li>To show results on the Hall of Fame.</li>
        <li>To keep the site secure and working: stopping abuse, investigating problems, fixing crashes.</li>
        <li>If analytics is on: to understand, in total, how the site is used.</li>
      </ul>
      <p>For visitors in the UK and EU, our legal basis is our legitimate interest: in running the game you asked to play, keeping it secure, and (if analytics is on) understanding how it's used. You can object to analytics at any time with the switch above, or with your browser's Global Privacy Control or Do Not Track setting.</p>

      <h2>Who we share it with</h2>
      <p>No one, except Google as described above when analytics is on, and authorities if the law requires it. We don't sell or rent personal information, and we don't share it for advertising.</p>

      <h2>How long we keep it</h2>
      <ul>
        <li>In-game activity: until the party ends, or {hours} hours after the last activity.</li>
        <li>Game results (Hall of Fame): until you delete your record, an admin deletes them, or you ask us to.</li>
        <li>Server logs: {retentionText(info)}.</li>
        <li>Information on your device: until you clear your browser's storage for this site.</li>
      </ul>

      <h2>Your choices and rights</h2>
      <ul>
        <li>Use a nickname, and change it in the lobby.</li>
        <li><strong>Delete your own record</strong>: open “See my record” on the phone you played with (on the home page, or in a party) and choose “Delete my record”. Your name is replaced with “Former player” in every past party, you leave the Hall of Fame's lists, and that phone forgets your nickname and profile ID. The other players' scores stay. Your nickname can remain in server logs for as long as we keep those, and in backups of the database until they're replaced.</li>
        <li>Ask us to see, correct or delete your results and other information, or to remove you from the Hall of Fame: contact <Contact info={info} />.</li>
        <li>Clear this site's storage in your browser settings to forget your nickname and profile ID. This doesn't delete your results, and without the ID your phone can't delete them later, so delete your record first.</li>
        <li>Turn analytics off above. We also honour Global Privacy Control and Do Not Track.</li>
      </ul>
      <p>Depending on where you live (for example under the GDPR or UK GDPR, or in California under the CCPA), you may have rights to access, correct, delete or move your information, and to object to or restrict how it's used. You can also complain to your local data protection authority. We won't treat you differently for using these rights.</p>

      <h2>Children</h2>
      <p>Holiday Party Night is made for family and friends' parties, and kids often play. It isn't meant for children under 13 to use on their own: an adult should host. Children should play with a first name or nickname. We don't knowingly collect more than that. If you think a child's information should be removed, contact <Contact info={info} /> and we'll delete it.</p>

      <h2>Security</h2>
      <p>The site uses HTTPS, stores passwords only as secure hashes, limits repeated attempts, sends strict browser security headers and keeps an audit trail of admin actions. No system is perfectly secure, but we work to protect your information and to fix problems quickly.</p>

      <h2>Changes</h2>
      <p>If this policy changes, we'll update it here and change the date at the top.</p>
    </LegalShell>
  )
}

export function TermsPage() {
  const info = useLegalInfo()
  const op = operatorOf(info)
  return (
    <LegalShell title="Terms and Conditions">
      <p>These terms cover your use of Holiday Party Night on this site. It's run by <strong>{op}</strong> ("we"). By hosting or joining a party you agree to them. If you don't agree, please don't use the site. See also the <Link to="/privacy">Privacy Policy</Link>.</p>

      <h2>The game</h2>
      <p>Holiday Party Night is a free party game: a TV shows the game, and players join with their phones using a room code. We may change, pause or stop the site or any game at any time, and parties may end if the server restarts or is updated.</p>

      <h2>Hosts</h2>
      <ul>
        <li>The host chooses who gets the room code and is responsible for the party, including keeping it suitable for everyone playing.</li>
        <li>An adult should host when children play, and supervise them.</li>
        <li>Hosts can remove players and end games. If a host PIN is required, keep it to people you trust to host.</li>
      </ul>

      <h2>Playing fair</h2>
      <p>When you use the site, please don't:</p>
      <ul>
        <li>use names, drawings, answers or notes that are hateful, harassing, sexually explicit, threatening, or otherwise inappropriate for the people you're playing with;</li>
        <li>share anyone's personal information, or pretend to be someone else;</li>
        <li>try to break, overload, scrape or get around the site's security, or use bots or scripts to play;</li>
        <li>use the site for anything unlawful.</li>
      </ul>
      <p>Challenges, missions and dares in the game are optional. Skip anything that's unsafe, unkind or makes someone uncomfortable. Hosts and admins may remove players or content, and we may block anyone who breaks these terms.</p>

      <h2>What you create</h2>
      <p>Your answers, drawings and notes stay yours. By using them in a party, you let us show them to that party and, for names, avatars and scores, on the public Hall of Fame, as described in the Privacy Policy. Anything you type is visible to the people at your party, so don't share anything private.</p>

      <h2>Our content</h2>
      <p>The game, its artwork, words, questions and code are © the Holiday Party Night authors, all rights reserved. The source code is published under a source-available licence: you can read it and suggest changes, but not copy, reuse or redistribute it without permission. See the <a href={`${REPO}/blob/main/LICENSE`} rel="noopener noreferrer" target="_blank">LICENSE</a>. Holiday Party Night is an independent project and isn't affiliated with any other game publisher.</p>

      <h2>Third-party services</h2>
      <p>If Google Analytics is switched on, Google's own terms and privacy policy apply to it (see the Privacy Policy). We aren't responsible for websites we link to.</p>

      <h2>No warranty</h2>
      <p>The site is provided free and "as is", without warranties of any kind, including that it will be available, uninterrupted, error-free or fit for a particular purpose. Scores, results and the Hall of Fame are for fun and may be reset or lost.</p>

      <h2>Limitation of liability</h2>
      <p>To the fullest extent the law allows, {op} won't be liable for any indirect, incidental, special or consequential loss, or for any loss of data, arising from your use of the site. Our total liability for any claim is limited to US $50. Nothing in these terms limits liability that can't be limited by law.</p>

      <h2>Changes and ending</h2>
      <p>We may update these terms. If we do, we'll change the date at the top, and continuing to use the site means you accept the new terms. You can stop using the site at any time.</p>

      <h2>Governing law</h2>
      <p>These terms are governed by the laws of {info?.jurisdiction ?? 'the place where the operator of this site lives'}, except where your local consumer law says otherwise.</p>

      <h2>Contact</h2>
      <p>Questions about these terms: <Contact info={info} />.</p>
    </LegalShell>
  )
}
