// Shapes of the snapshots the server pushes. Mirrors Room.BuildHostView / BuildPlayerView.

export type Stage = 'lobby' | 'roundintro' | 'playing' | 'roundresults' | 'finished'

export interface GameInfo {
  id: string
  name: string
  icon: string
  tagline: string
  howTo: string[]
  minPlayers: number
  approxMinutes: number
  /** Which of the game's art styles the edition uses (e.g. "balloon"); absent = the default. */
  art?: string | null
}

export interface Who {
  id: string
  name: string
  avatar: string
}

export interface HostPlayer extends Who {
  score: number
  roundPoints: number
  connected: boolean
  isHeadElf: boolean
}

interface CommonView {
  roomCode: string
  /** The party's edition id (see lib/edition.ts). */
  edition: string
  /** What the party is for (Birthday, Snow Day…); null when the edition has no occasions. */
  occasion: { id: string; label: string; emoji: string; relaxed: boolean } | null
  stage: Stage
  version: number
  serverNow: number
  stageEndsAt: number
  pace: 'normal' | 'relaxed'
  doubleFinale: boolean
  /** 'everyone': a no-losers party (#247). Totals and ranks are hidden (the server sends 0) and everyone gets an award. */
  ending: 'podium' | 'everyone'
  /** Superlatives, only once the party is finished. */
  awards: PartyAward[] | null
  /** The guest of honor's player id, if the host crowned someone. */
  guestId: string | null
  /** Last time's winner, back to defend the title (#240): their player id and e.g. "Christmas 2025". */
  champion: { id: string; since: string } | null
  /** This is the last game and it scores double. */
  finale: boolean
  roundIndex: number
  game: GameInfo | null
  phase: string | null
  phaseEndsAt: number
  /** Set while the host has paused the party. */
  paused: { title: string; text: string } | null
  /** A Watch Party's halftime predictions, once started. */
  predictions: Predictions | null
}

/** Scores are [first team, second team]. */
export interface Predictions {
  first: string
  second: string
  open: boolean
  /** The games are over and the podium is waiting for the final whistle. */
  waiting: boolean
  count: number
  mine: number[] | null
  final: number[] | null
  /** Everyone's, once locked. */
  picks: { player: Who; pick: number[]; points: number }[] | null
}

export interface PartyAward { icon: string; title: string; why: string; player: Who }
/** `from` is null when it was sent anonymously. */
export interface Shoutout { id: number; from: string | null; avatar: string | null; text: string }
export interface NewsItem { id: number; kind: string; text: string; avatar: string | null }
export interface InboxNote { id: number; from: Who | null; text: string; toAll: boolean }

export interface HostView extends CommonView {
  /** Seconds the current rules screen lasts in total (the admin's "intro" setting for the game). */
  introSeconds?: number
  gameId: string
  surprises?: { on: boolean; betsOpen: boolean; betCount: number }
  news: NewsItem[]
  /** Shout-outs to the guest of honor; only on the scores screen, and only if there are any. */
  spotlight: Shoutout[] | null
  maxPlayers: number
  players: HostPlayer[]
  ranking: string[]
  playlist: GameInfo[]
  // eslint-disable-next-line @typescript-eslint/no-explicit-any
  round: any
}

export interface PlayerSurprises {
  on: boolean
  /** Open on the scores screen between games. */
  bet: { nextGame: string | null; nextIcon: string | null; pick: string | null } | null
  /** Your secret mission, if you have one. */
  mission: string | null
  /** Head Elf only: the mission to judge. */
  judge: { name: string; avatar: string; text: string } | null
}

export interface PlayerView extends CommonView {
  surprises?: PlayerSurprises
  inbox: InboxNote[] | null
  noteCooldownUntil: number
  you: Who & { score: number; rank: number; roundPoints: number; isHeadElf: boolean }
  headElfName: string | null
  playerCount: number
  players: (Who & { connected: boolean })[]
  playlist: string[]
  /** Host only, in the lobby: every game, named for this edition. */
  catalog: LobbyGame[] | null
  /** Host only, in the lobby: which editions they may switch to. */
  editionChoice: EditionChoice | null
  /** Host only, in the lobby: what the party can be for. */
  occasionChoice: OccasionChoice | null
  /** Host only, in a Reunion lobby. */
  familyFacts: FamilyFactsState | null
  /** Host only: the halftime predictions can be started now. */
  canPredict: boolean
  roundCount: number
  spectating: boolean
  // eslint-disable-next-line @typescript-eslint/no-explicit-any
  round: any
}

export interface LobbyGame extends GameInfo {
  /** In this edition's default line-up. */
  recommended: boolean
  /** Set for a game themed for another edition, e.g. "🎄 Christmas". */
  themedFor: string | null
}

export interface EditionChoice {
  current: string
  reason: string
  suggested: string | null
  locked: boolean
  options: { id: string; label: string; emoji: string }[]
}

export interface OccasionChoice {
  current: string | null
  /** `problem` says why an occasion can't be picked (too few questions); null = it can. */
  options: { id: string; label: string; emoji: string; blurb: string; problem: string | null }[]
}

export interface FamilyFact { question: string; answer: string; wrong1: string; wrong2: string }

export interface FamilyFactsState {
  count: number
  /** Who wrote them, when that isn't you; then `facts` is null. */
  by: string | null
  facts: FamilyFact[] | null
  min: number
  max: number
  maxQuestion: number
  maxAnswer: number
}

export interface RoomEvent {
  name: string
  payload: unknown
}

export interface AppConfig {
  hostPinRequired: boolean
  version: string
  maxPlayers: number
  maxNameLength: number
  avatars: string[]
  avatarArt?: import('./avatars').AvatarArt[]
  games: GameInfo[]
  edition: import('./edition').Edition
}
