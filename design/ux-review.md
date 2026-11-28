# UI/UX review (phase 5)

Review of ClipGoblin from the point of view of its target group, done after
phases 0–4. Method: personas, end-to-end journeys, a heuristic review of
every screen (screenshots at 800×500, 1400×860 and maximised on 2560×1440),
empty, loading and error states, and keyboard use.

## Target group

PC gamers with an NVIDIA card who record with Instant Replay. They are not
video editors: they want to get from "that was a great moment" to a shared
clip in under a minute, and their recordings pile up and eat disk space.

### Personas

- **Lena, 19, casual clipper.** Plays Fortnite and Valorant on a 15" laptop
  (1080p, often a small window next to Discord). Wants to send a funny
  moment to friends on Discord. Not technical; will not read help texts and
  gives up if the first screen doesn't make sense.
- **Marco, 27, small YouTube channel.** Plays Battlefield and Call of Duty
  on a 1440p desktop and uploads two or three clips a week. Cares about
  quality, likes keyboard shortcuts, notices sloppy cuts.
- **Tom, 35, disk cleaner.** Has hundreds of gigabytes of replays from
  years of gaming. Mostly wants to find the big, old ones and delete them;
  cuts a clip only now and then.

## Journeys

| # | Journey | Persona | Verdict |
|---|---------|---------|---------|
| J1 | First start: find the replays | all | Works when the NVIDIA folder is detected; a wrong or empty folder leaves a blank screen with no explanation |
| J2 | Find a moment and watch it | Lena, Marco | Good; search with no results is blank, and in a small window the timeline is too short to scrub |
| J3 | Cut a clip and share it on Discord | Lena | Works, but nothing in the library says that clips are made in the player with I/O |
| J4 | Cut a clip and upload it to YouTube | Marco | Works end to end (with a client id); the export dialog hides the file name |
| J5 | Clean up old, large recordings | Tom | Works (sort by size, multi-select, Recycle Bin); long game names can't be read |

## Findings

Priority: **P1** fix in this round (blocks or confuses a journey),
**P2** fix in this round if cheap, **P3** later.

| # | P | Where | Finding | Fix |
|---|---|-------|---------|-----|
| F1 | P1 | Library | Empty library is a blank area: no reason, no next step (J1) | Empty state naming the folder, where Instant Replay saves, and "Choose folder" |
| F2 | P1 | Library | Search without results is blank | "No recordings match …" with "Clear search" |
| F3 | P1 | Library | The search box shrinks to the width of the typed text | Fixed width |
| F4 | P1 | Player | At small window sizes the timeline is ~100 px, too short to find a moment (J2, J3) | Timeline gets its own row above the controls |
| F5 | P1 | Export | Lossless hint still says the video may run past the out-mark; the end is exact now | New wording |
| F6 | P1 | Library | Nothing tells new users how to play or clip (J3) | Hint in the action bar when nothing is selected |
| F7 | P2 | Export | "Save as" shows the start of the path; the file name is cut off | Show file name and folder separately |
| F8 | P2 | Library | Clip cards are titled "Clip 0m04s-0m07s" | Title is the game (or Highlight label), the clip range goes into the details |
| F9 | P2 | Library | Long game names are cut off in the sidebar with no way to read them | Tooltip with the full name |
| F10 | P2 | Library | First scan of a big library shows placeholders with no progress | "Loading thumbnails 42 / 300" in the action bar |
| F11 | P2 | Dialogs | Dialogs have minimise and maximise buttons | Hide them |
| F12 | P2 | Export | Enter does nothing after choosing a preset in the list | Enter exports from anywhere in the dialog |
| F13 | P2 | Player | Icon-only buttons (⏯, ◂, ▸, ⛶, ?) have no accessible names | Automation names for screen readers |
| F14 | P3 | Library | Context menu shows "Return" for Enter | — |
| F15 | P3 | Library | "Unsorted" doesn't say what is in it (OBS and other recordings without a game) | Rename or explain with a tooltip |
| F16 | P3 | Library | With `--folder` the folder source reads "Chosen by you" | "Only for this session" |
| F17 | P3 | Player | Upload progress is only visible in the library | — |
| F18 | P3 | Library | Wide windows leave unused space right of the grid | — |

## Visual pass ("playful goblin")

One purple surface scale, goblin green as the only accent, gold and
blue only for the highlight and clip badges. Buttons follow one
hierarchy: filled green for the main action, subtle for secondary ones,
red for destructive ones and filled red to confirm a delete.

Contrast (WCAG 2.1, AA needs 4.5 for normal text):

| Pair | Ratio |
|------|-------|
| Text on window | 16.3 |
| Muted text on card / hover / selected item | 6.3 / 5.4 / 4.8 |
| Danger text on panel / on danger hover | 7.1 / 5.5 |
| Dark text on green / red buttons | 11.8 / 7.4 |
| Gold / blue / green badge text | 12.8 / 9.6 / 11.3 |

Keyboard focus is visible everywhere it was checked: a white frame on
list items and buttons, the green border on text boxes.

## Status

All findings F1–F18 are fixed. F14 was solved by dropping the key label
from the Play menu item, because Avalonia names the Enter key "Return"
and offers no public way to rename it. F18 centres the grid instead of
stretching the cards.

Still open: watching a few real gamers walk through the journeys while
thinking aloud. The review above is a heuristic one and can't replace
that.
