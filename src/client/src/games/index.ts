import { CharadesRelay } from './CharadesRelay'
import { ChimneyDrop } from './ChimneyDrop'
import { CocoaEstimates } from './CocoaEstimates'
import { CookieJar } from './CookieJar'
import { CountdownFreeze } from './CountdownFreeze'
import { ElfTelephone } from './ElfTelephone'
import { FamilyTree } from './FamilyTree'
import { FibbingElves } from './FibbingElves'
import { GiftAuction } from './GiftAuction'
import { HotTake } from './HotTake'
import { KnowTheGuest } from './KnowTheGuest'
import { MerryMinds } from './MerryMinds'
import { NaughtyOrNice } from './NaughtyOrNice'
import { OddElfOut } from './OddElfOut'
import { ReindeerQuiz } from './ReindeerQuiz'
import { SecretSanta } from './SecretSanta'
import { ShelfShuffle } from './ShelfShuffle'
import { SketchySanta } from './SketchySanta'
import { SleighSort } from './SleighSort'
import { SnowballShowdown } from './SnowballShowdown'
import type { GameUi } from './types'
import { WouldYouRather } from './WouldYouRather'

/** Game id (server GameInfo.Id) → its TV and phone views. Add new games here. */
export const GAMES: Record<string, GameUi> = {
  'reindeer-quiz': ReindeerQuiz,
  'naughty-or-nice': NaughtyOrNice,
  'fibbing-elves': FibbingElves,
  'merry-minds': MerryMinds,
  'cocoa-estimates': CocoaEstimates,
  'snowball-showdown': SnowballShowdown,
  'sketchy-santa': SketchySanta,
  'sleigh-sort': SleighSort,
  'chimney-drop': ChimneyDrop,
  'secret-santa': SecretSanta,
  'odd-elf-out': OddElfOut,
  'gift-auction': GiftAuction,
  'elf-telephone': ElfTelephone,
  'shelf-shuffle': ShelfShuffle,
  'cookie-jar': CookieJar,
  'hot-take': HotTake,
  'would-you-rather': WouldYouRather,
  'countdown-freeze': CountdownFreeze,
  'know-the-guest': KnowTheGuest,
  'charades-relay': CharadesRelay,
  'family-tree': FamilyTree,
}
