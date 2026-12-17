# UX review (ux-design pass, 17.12.2026)

Findings on the built app, most serious first, and what was done.

1. **Newer on drive could not be inspected.** The drive card said there were newer files but listed none; the folder
   button went straight to a confirmation alert with 12 names. Now a **popover** (a list tied to one control) opens on
   click from the folder's *Newer on drive* button or the card's *Show Files*: each file with *new* or *newer* and its
   size, *Show on Drive*, and *Take N onto This Mac* (or *Take All* and *Take* per folder). No alert: taking is undone
   from the Trash. Hover only adds tooltips; the list itself needs scrolling and an action, so it is not a hover.
2. **Errors were a dead end.** The *Errors: N* pill now opens the same popover with what was not copied and why,
   *Try Again* and *Open Log*. The folder keeps its last 50 error lines.
3. **Window size.** It opened at a fixed 1120×760. Now 80 % of the work area at first launch, then the saved frame,
   shrunk and moved inside the work area; the minimum size never exceeds the screen.
4. **Log noise.** Every pass wrote "checking", and the hourly pass "all on the drive already" for every folder. Now the
   log keeps what was copied, what failed, newer files found on the drive, and the result of a sync you asked for.
5. **Words.** One term per idea (docs/GLOSSARY.md): *Sync automatically* (was "Keep up by itself"), *Updated today
   21:11* (was "Synced"/"Синхр."), *Clear Log*, *Choose Drive…* as the primary button when no drive is chosen.
   Icon-only buttons say what they do: "Sync this folder now".
6. **Color.** A folder that is not ticked and not on the drive is no longer shown in warning orange: only ticked folders
   warn.

UX:
- Flow: Newer on drive button on a folder, or Show Files on the drive card -> popover with the files -> Take N onto This Mac -> popover closes, the folder shows "Taking from drive", the log says what was taken -> older Mac versions in the Trash
- Surface: popover (a list and one action tied to one control)
- States: no list yet ("The list appears after the next check"); more than 200 ("and N more"); errors popover with Try Again
- Words: "Newer on Drive — Pictures", "Take 5 onto This Mac", "Show on Drive", tags "new" / "newer"
- Access: the pill and buttons are pressable with VoiceOver; Escape and a click outside close the popover

Not done here: keyboard focus through the folder rows (they are custom views, reached by mouse and VoiceOver only).

## Places, modes, Compare, drives, settings file (18.12)

UX:
- Flow (a folder's place): settings button in the row -> Folder Settings popover -> Where: Change… -> folder picker on the drive (only inside the drive; outside: an alert says why) -> the row's path changes. Default puts it back.
- Flow (Mirror): Folder Settings -> Mode: Mirror -> the popover counts what would go to the drive's Trash and lists the first files -> Turn On Mirror or Cancel -> the row shows a Mirror tag; the next pass trashes the extras.
- Flow (Compare): Folder Settings -> Compare with Drive… -> sheet: counts (only on this Mac, only on the drive, different), the files grouped, which side is newer and both sizes -> the line under the list says what each button puts in which Trash -> Like This Mac (primary) or Like the Drive, or Close / Escape.
- Flow (drive): Change Drive ▾ on the drive card or in Settings -> menu of connected drives with free space, drives used before (not connected), Other Folder….
- Flow (settings file): Settings -> DriveSync Settings -> Export… / Import… (confirmation "Replace the Current Settings?") / Show File; also in the File menu.
- Surfaces: popover for one folder's few choices; sheet for Compare (a short task that ends in one of two actions or Close); menu for picking a drive; alert only before replacing settings.
- States: drive not connected (Compare and Mirror say so instead of counting); the same folders ("Nothing to do"); counting (spinner); more than 200 (the first 200 shown).
- Words: Change Drive, Folder Settings — <name>, Where, Mode: Add / Mirror, Turn On Mirror, Compare with Drive…, Like This Mac, Like the Drive, Offer folders from, Export…, Import….
- Access: Escape closes the sheet and the popover; every icon button has a tooltip that starts with a verb.

## First launch (18.12)

Missed in the first review: the screens were checked one by one, the path of a new user from launch to the first
copy was not. The app started copying before anything was chosen.

UX:
- Flow: launch -> Full Disk Access (macOS) -> Folders page with a line "Nothing is copied yet…" and Start Syncing -> choose the drive, tick folders, set places and modes -> Start Syncing (also the sidebar's Start) -> first pass, then automatic.
- States: no drive ("Choose the drive, tick the folders…", Start disabled); drive, nothing ticked (Start disabled); ready to start; started (the line is gone).
- Rule: nothing is copied by itself until Start Syncing. Settings from before this change, with a drive and a ticked folder, count as started.
