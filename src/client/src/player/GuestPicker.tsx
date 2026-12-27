import type { PlayerView } from '../lib/types'

/** Host only: who is the guest of honor (nobody by default). In the lobby and between games. */
export function GuestPicker({ view, run }: { view: PlayerView; run: (cmd: string, data?: unknown) => Promise<void> }) {
  return (
    <label className="field guest-pick">
      <span>👑 Guest of honor</span>
      <select className="input" value={view.guestId ?? ''} onChange={(e) => void run('guest', { playerId: e.target.value || null })}>
        <option value="">Nobody</option>
        {view.players.map((p) => <option key={p.id} value={p.id}>{p.name}</option>)}
      </select>
    </label>
  )
}
