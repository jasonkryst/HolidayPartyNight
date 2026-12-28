# Party Night extras: Charades Relay, Family Tree, pause and halftime predictions

Issues #86 and #84, the last stories of the Party Night epic (#93). Approved by the owner on 2026-12-27.
Three pull requests, in this order. Each is a `feat:` (release-please raises the minor version).

**Never:** a prompt or family fact on a screen that shouldn't have it; one party's family facts reaching another party.
**Not here:** a word filter for typed text (#5). Typed text keeps today's protections: length caps, rate limits, escaped output.

## 1. Charades Relay (`charades-relay`, closes #86)
- Up to 4 actors (setting `turns`, 1–10), 60 s each (setting `seconds`, 30–120). 3+ players. Draws 8 prompts per actor into one shared queue.
- Phases: `ready` (6 s, who's up) → `act` → `recap` (8 s).
- The first correct guess scores for guesser and actor: 100 easy, 150 medium, 200 hard (content tag; untagged = medium). The next prompt appears at once.
- **Pass** carries the prompt's number, so a tap that arrives after a correct guess doesn't skip the next prompt.
- The TV gets the timer, the number of guesses and who scored: never a prompt or a typed guess, even in the recap. Phones list the prompts in the recap.
- Content: 60 Party Night prompts; 32 Christmas prompts (in the picker, not the default line-up).

## 2. Family Tree (`family-tree`, part of #84)
- Reunion lobby: the Captain adds up to 12 facts (question ≤ 100 characters, right answer and two wrong ones ≤ 40). Offered from 3 facts, like the guest's game.
- Facts live in the room (and its saved state), never in the shared `content` table. Only the author's phone is ever sent them; it also keeps a copy to load into a later party.
- The author is the quizmaster: they don't answer, and earn up to 200 a question by the share of players who got it right. If they've left, everyone plays.

## 3. Pause and halftime predictions (closes #84 and #93)
- **Pause**, any party, any time after the start: the party's clock stops and resumes with the same time left. Phones follow the server's clock, so nothing on screen moves. Survives a restart.
  Considered and dropped: pausing only between games, and restarting the interrupted game; both are worse at halftime.
- **Predictions**, Watch Party: while paused, the Captain names two teams and everyone predicts the final score. At the final whistle the Captain enters it: right winner 200, closest total 200, exact score 300 more.
- If the party would finish first, the TV waits before the podium until the score is entered or called off.

## Checks for every part
Unit tests for allowed and refused actions, browser tests, 320×568 phones and 1280×610 to 3840×2160 TVs, docs, and all of `scripts/local-ci.sh` before the PR opens.
