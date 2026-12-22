| `ExerciseRotation` | Picks the next exercise suggestion. No saved shuffle: works out what this round has shown from history. |
| `SettingsViewModel` | The Settings window's draft. Validates, saves, then applies, in that order. |
| `AtomicFile` | Replaces a file whole or not at all, retrying briefly when Windows says it is in use. |
| `TrayController` || `0.4.0` |# SitStand

A small menu-bar / system-tray app that tracks how long you've been sitting, interrupts you when it's time to move, and keeps an honest record of whether you actually did.

Cross-platform .NET 10 + Avalonia. Runs on macOS (Apple Silicon and Intel) and Windows. Everything stays on your machine.

## Design in three sentences

1. **Time is never counted, only computed.** The app stores timestamps (`StretchStartedAt`) and derives elapsed time from `now`. Sleep, suspend, and starved timers cannot corrupt it.
2. **The timeline is a list of segments, not a set of counters.** Every statistic — breaks, longest sit, average sit, moving time — is a projection over `Segment` records. Change how you define a metric and history recomputes.
3. **Gaps are recorded as gaps.** If the machine sleeps for three hours, the open sitting stretch is closed at the last known heartbeat and the gap is written as `Away`. Your "longest sitting stretch" is never a lie about a closed laptop.

## Layout

```
src/
  SitStand.Core/        Domain, tracker, scheduler, stats. Zero UI dependencies. This is the app.
  SitStand.Storage/     Append-only JSONL journal, heartbeat file, settings.json, per-OS paths.
  SitStand.App/         Avalonia shell: tray icon + native menu, alert window, dashboard, Settings and About windows.
tests/
  SitStand.Core.Tests/  184 tests. Tracker behaviour against FakeTimeProvider (sleep, snooze, skip, check-ins,
                        midnight, DST, restarts), exercise shuffle, failed and invalid settings files, plus
                        version metadata and the icon files.
  SitStand.App.Tests/   48 tests. The Settings window: saving, validation, recovery, keyboard use and layout. Runs
                        the real window without a display. Set SITSTAND_SCREENSHOT_DIR to a folder to keep the pictures.
artwork/
  SitStand-icon.png     Master app icon artwork, 1024 x 1024. The icon files below are generated from it.
scripts/
  bundle-macos.sh       Builds a menu-bar-only SitStand.app.
  generate-icons.cs     Regenerates the Windows .ico and macOS .icns from the master artwork.
Directory.Build.props   Version, product name, copyright: the one place they are set.
```

Key types:

| Type | Role |
| --- | --- |
| `ActivityTracker` | The only thing allowed to change the timeline. All commands are `(state, command, now) → journal entries`. |
| `ActivityHistory` | In-memory fold of the journal into `Segment` / `Reminder` lists. Same code path for replay and live. |
| `TrackerLoop` | The one timer. Ticks every 10 s, calls `Tick()`, writes the heartbeat. Never sleeps "until the reminder". |
| `DailyStatsCalculator` | Clips segments to a `DayWindow` and sums. DST-safe, honours the configurable day boundary. |
| `TrayController` | Builds the native menu in code, refreshes the live header, renders the state icon. |

## Build, test, run

```bash
dotnet test
```

```bash
dotnet run --project src/SitStand.App
```

On Windows a tray icon appears (Windows 11 hides new icons in the overflow chute by default — drag it out once). On macOS, running via `dotnet run` gives you a menu-bar item but macOS may still show a Dock icon; use the bundle script below for the real menu-bar-only experience.

### The menu

```
Sitting: 37:14  ·  snoozed ×1
Today: 3 movement breaks  ·  longest sit 52m
────────────────────────────
I'm Moving
I'm Standing
Back to Sitting
────────────────────────────
Snooze 10 minutes
Pause reminders for 1h 0m
────────────────────────────
Open Dashboard
Settings…
Open Data Folder…
────────────────────────────
About SitStand
Quit SitStand
```

Icon shape is the activity (disc = sitting, bar = standing, ring = moving); colour is urgency (green → amber at 75 % of the interval → red when due or overdue; grey when paused). On Windows, left-click opens the dashboard; right-click opens the menu. On macOS, click opens the menu. These tray and menu-bar icons are drawn at run time and are separate from the app icon (see [App icon](#app-icon)).

**About SitStand** shows the version, the Git commit it was built from, the operating system and architecture, the development team, and a link to the GitHub repository. The version, commit and system lines can be selected and copied into a bug report.

### The alert

When a reminder is due, a small always-on-top window appears centre-screen. It is deliberately *not* an OS notification: toasts get swallowed by Focus Assist / Do Not Disturb, need per-platform registration, and vanish into a notification centre — the opposite of what an interrupt is for.

There are three kinds of reminder. They share the one window, and only one is ever on screen.

**Time to move** — after `sittingReminderInterval` sitting or `standingReminderInterval` standing. Buttons: **I'm Moving / I'm Standing / Snooze / Skip**.

- **I'm Moving** — closes the sitting stretch, opens a `Moving` segment. Click **Back to Sitting** when you return.
- **I'm Standing** — opens a `Standing` stretch. Standing still is also sedentary, so it gets its own (longer) reminder interval rather than switching reminders off.
- **Snooze** — pushes the reminder out; the sitting stretch keeps accumulating. The menu shows `snoozed ×N`.
- **Skip** — restarts the reminder clock from now; the sitting stretch keeps running.
- **No answer for `reminderTimeout`** (default 3 min) — recorded as `Ignored`; the reminder comes back after `snoozeDuration`.

**Movement Reminder** — after `movingReminderInterval` (default 90 min) in I'm Moving: *"You've been moving for 90 minutes. Just checking in to see if you're still moving."* Buttons: **Back to Sitting / I'm Standing / Still Moving**.

- **Still Moving** — the next check-in comes one full interval later. The moving stretch carries on: its recorded time is not reset and it is still one movement break.
- **No answer** — recorded as `Ignored` and nothing else changes: you stay in Moving, and the next check-in comes one interval after this one appeared (not after `snoozeDuration`).

**Standing Movement Reminder** — every `standingExerciseReminderInterval` (default 30 min) while you stand: *"You've been standing for 30 minutes."* plus one of your exercise suggestions, in shuffled order: each is shown once before any comes round again, and never the same one twice running. Buttons: **I'm Moving / Still Standing / Back to Sitting**.

- **Still Standing** — restarts only the exercise clock. The standing time and the 90-minute standing reminder are untouched.
- **No answer** — recorded as `Ignored`; you stay standing, and the next suggestion comes 30 minutes after this one appeared.
- Only **I'm Moving** records a movement break. Still Standing and ignoring never do.
- At 90 minutes the standing reminder and the third exercise reminder fall due together. Only the standing reminder appears, and the exercise clock restarts from then, so the next suggestion is at 120 minutes. With an exercise interval as long as the standing one or longer, the standing reminder keeps coming first and suggestions may never appear; the Settings window points this out. More generally, whenever a reminder fires, the exercise clock restarts. A reminder that is still on screen holds back any other until it is answered or times out.

All three kinds respect pause, snooze (the menu's Snooze holds back the next one, whichever kind), active hours and sleep. After a quick restart, the check-in clocks pick up from the journal rather than starting over. Each exercise reminder also records which suggestion it showed, so the shuffle carries on across restarts and after you edit the list.

## Settings

Choose **Settings…** from the menu. Nothing changes until you press **Save**, which checks the settings, writes them to `settings.json` and uses them straight away. **Cancel** (or Esc) discards your changes.

- **Reminders** — how long you can sit, stand or move before a reminder, how often to suggest an exercise while you stand, snooze length, and how long an unanswered reminder stays up. The standing, moving and exercise reminders can be switched off.
- **Schedule** — active hours and days, and how long **Pause reminders** lasts. Under **Advanced**: when a new day starts, how long a gap counts as being away, and buttons to open or reload `settings.json`.
- **Exercises** — add, edit or remove exercise suggestions, or uncheck one to stop seeing it. **Restore Built-in Exercises** brings back the original eight and keeps your own.

**Restore Defaults** resets everything on the Reminders and Schedule tabs, including Advanced. It never touches your exercises. Like everything else, it takes effect when you save.

Active days are calendar days. When hours run past midnight, the part after midnight belongs to the next day: with 22:00 to 06:00 on weekdays, Friday night's reminders stop at midnight, because Saturday isn't selected.

### settings.json

The window covers every setting, so there is no need to edit this file. You still can: use **Open Settings File…**, then **Reload Settings**, both under Schedule > Advanced.

```jsonc
{
  "sittingReminderInterval": "00:50:00",
  "standingReminderInterval": "01:30:00",   // null disables standing reminders
  "movingReminderInterval": "01:30:00",     // Movement Reminder check-in while moving; null disables it
  "standingExerciseReminderInterval": "00:30:00", // Standing Movement Reminder, repeats while standing; null disables it
  "exerciseSuggestions": [                  // every exercise, including any that are switched off; [] for none
    "March in place.",
    "Gently stretch your legs.",
    "Touch or reach toward your toes, as comfortable.",
    "Do some calf raises.",
    "Alternate lifting your knees.",
    "Shift your weight from side to side.",
    "Take a short walk.",
    "Do some gentle squats."
  ],
  "disabledExerciseSuggestions": [],        // new in 0.4.0: the ones from the list above that are switched off
  "snoozeDuration": "00:10:00",
  "reminderTimeout": "00:03:00",            // unanswered alert → Ignored
  "gapThreshold": "00:05:00",               // silence longer than this = machine was asleep / app wasn't running
  "pauseDuration": "01:00:00",              // "Pause reminders" menu item
  "dayStartsAt": "04:00:00",                // 1 a.m. work counts toward the previous day
  "activeHours": null                       // or: { "start": "08:00", "end": "18:00", "days": "Weekdays" }
}
```

`days` accepts flag names: `Monday`, …, `Weekdays`, `Weekend`, `EveryDay`, or combinations like `"Weekdays, Saturday"`. Tracking runs regardless of active hours; only reminders are gated. Comments and trailing commas are tolerated, but saving from the Settings window rewrites the file without them.

A settings file from an earlier version keeps working: any key it doesn't mention takes the default shown above. Going back to 0.3.0 works too, except that it ignores `disabledExerciseSuggestions` and shows those exercises again. Intervals must be positive. The window works in minutes, but keeps a hand-written value such as `"00:00:20"` as it is unless you change it.

### If something is wrong with the file

- **At startup**, SitStand runs with the defaults, opens the Settings window and says what is wrong and on which line. The menu shows **⚠ Settings file problem…** until it's dealt with. The file itself is left alone.
- **On reload**, the settings already in use stay in use.
- **On save**, the current settings are first copied to `settings.json.bak`. If that can't be done, nothing is replaced. A file with a mistake in it is only replaced after the window has said so, and a copy is kept as `settings.invalid-<date>-<time>.json`. If the copy can't be made, the file isn't replaced.
- **If a save fails**, your changes stay in the window, and the saved settings are as they were. Files are written to a temporary file first and then moved into place, so there is never a half-written one.

`settings.json.bak` is the last valid version SitStand read or replaced. **Use Last Valid Settings** in the warning loads it into the window.

On Windows, replacing a file fails while another program has it open, and virus scanners and the search indexer briefly open files that have just been written. SitStand retries for about 0.6 seconds, then reports the error, so a real permission problem is not hidden. A read-only file is reported at once.

## Data

| | Location |
| --- | --- |
| Windows | `%APPDATA%\SitStand\` |
| macOS | `~/Library/Application Support/SitStand/` |
| Linux | `~/.local/share/SitStand/` |

Set `SITSTAND_DATA_DIR` to point somewhere else (handy for a throwaway test copy).

```
settings.json
settings.json.bak         last valid settings
heartbeat                 last "alive" timestamp, rewritten every 10 s
instance.lock             single-instance guard
journal/journal-2026.jsonl
logs/sitstand-20260928.log
```

The journal is one JSON object per line, append-only, one file per year:

```json
{"type":"segment-opened","segmentId":"…","activity":"Sitting","at":"2026-09-28T09:00:00-04:00","source":"Startup"}
{"type":"reminder-fired","reminderId":"…","at":"2026-09-28T09:50:00-04:00","activity":"Sitting"}
{"type":"reminder-responded","reminderId":"…","at":"2026-09-28T09:50:41-04:00","response":"Moving"}
{"type":"segment-closed","segmentId":"…","at":"2026-09-28T09:50:41-04:00","source":"UserAction"}
{"type":"segment-opened","segmentId":"…","activity":"Moving","at":"2026-09-28T09:50:41-04:00","source":"UserAction"}
```

Nothing is ever rewritten. A bad line is skipped with a warning in the log. Hand-editing is fine; the `type` property can be anywhere in the object. `source` tells you whether a boundary was a click (`UserAction`), a restart (`Startup`), or inferred (`GapInferred`, `AutoClosed`).

A `reminder-fired` line for a check-in carries `"kind":"MovingCheckIn"` or `"kind":"StandingExercise"`. Since 0.4.0 an exercise reminder also has `"suggestion"`, the exercise it showed; older lines without it, and older versions of the app reading it, are both fine. A break reminder has no `kind`, which keeps those lines exactly as they were, and older journals read as before. A check-in's `response` is what you chose: `Moving`, `Standing`, `Sitting`, `Continued` (Still Moving / Still Standing) or `Ignored`. Back to Sitting on a "time to move" reminder is still recorded as `Skipped`.

## Version and build information

The version is set once, as `VersionPrefix` in [Directory.Build.props](Directory.Build.props), along with the product name, description and copyright. The .NET SDK turns these into the assembly's version attributes. The About window, the Windows exe's version resource and the macOS `Info.plist` all take the version from there, so no UI file contains a version number.

| Build | Command | Version |
| --- | --- | --- |
| Development (default) | `dotnet build`, `dotnet run`, any publish | `0.4.0-dev`, with a **Development build** label in About |
| Official release | add `-p:OfficialRelease=true` | `0.4.0` |

The SDK appends the Git commit automatically, so the full informational version is `0.4.0-dev+<40-character commit hash>`. About shows the first seven characters; hover over them for the full hash. A build from a source archive with no `.git` folder shows the commit as *not recorded*.

Where the version appears:

- **About SitStand**: version, development label, commit, operating system and architecture.
- **Windows**: in the exe's Properties, the Details tab shows the product version (with the commit), file version `0.4.0.0` and copyright.
- **macOS**: Finder's Get Info shows `0.4.0`. `bundle-macos.sh` writes `VersionPrefix` into `CFBundleShortVersionString` and `CFBundleVersion`, because macOS only accepts numbers there. The `0.0.0` in the checked-in `Info.plist` is a placeholder.

To prepare a release, change `VersionPrefix`, then build with `-p:OfficialRelease=true`. Tagging and publishing a release are separate manual steps.

## App icon

The master artwork is [artwork/SitStand-icon.png](artwork/SitStand-icon.png): 1024 x 1024, transparent outside the rounded square. These files are generated from it and committed:

| File | Used for |
| --- | --- |
| `src/SitStand.App/Assets/SitStand.ico` | Windows exe icon (File Explorer, taskbar) and window title bars. 16 to 256 px. |
| `src/SitStand.App/Assets/SitStand-512.png` | The icon in the About window. |
| `src/SitStand.App/macos/AppIcon.icns` | The macOS app bundle icon (Finder, Get Info). 16 to 1024 px, standard and Retina. |

After changing the artwork, regenerate them:

```bash
dotnet run scripts/generate-icons.cs
```

The script uses SkiaSharp, which NuGet downloads the first time. The app itself does not use SkiaSharp and makes no network calls.

## macOS bundle

```bash
./scripts/bundle-macos.sh                          # osx-arm64 → artifacts/SitStand.app, development build
OFFICIAL_RELEASE=true ./scripts/bundle-macos.sh    # official release build
```

The bundle sets `LSUIElement` (no Dock icon), includes `AppIcon.icns`, takes its version from `Directory.Build.props`, and is ad-hoc signed, which is enough to run on the machine that built it. If you copy it elsewhere Gatekeeper will object until you either strip the quarantine attribute (`xattr -dr com.apple.quarantine SitStand.app`) or sign with a Developer ID and notarize. Change `CFBundleIdentifier` in `src/SitStand.App/macos/Info.plist` before doing that.

If Finder keeps showing an old icon after a rebuild, run `touch artifacts/SitStand.app` or move the app to another folder and back.

## Windows publish

```bash
dotnet publish src/SitStand.App -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -o artifacts/win-x64
# official release build: add -p:OfficialRelease=true
```

`SitStand.exe` carries the app icon and version details. Unsigned executables get a SmartScreen warning on other machines. That's a code-signing certificate problem, not a code problem.

## Verifying it (suggested first-week checklist)

- [ ] In **Settings…**, set the sitting reminder to 2 minutes and unanswered reminders to 1 minute, save, and watch the icon go green → amber → red and the alert appear.
- [ ] Click **I'm Moving**, wait a minute, click **Back to Sitting**. Dashboard should show 1 break, moving ≈ 1m.
- [ ] Let an alert time out. Dashboard should show 1 ignored; a second alert should appear `snoozeDuration` later.
- [ ] Snooze once and confirm the header shows `snoozed ×1` and `Sitting:` keeps counting.
- [ ] Close the lid / sleep for > 5 minutes. On wake: header should read `Sitting: 00:0x`, and the dashboard should show an `Away` stretch — not a giant sit.
- [ ] Quit and relaunch quickly. Header should continue from where it was, not reset.
- [ ] Kill the process (Task Manager / `kill -9`), wait 10 minutes, relaunch. Open segment should be closed at the last heartbeat with `Away` after it.
- [ ] Set active hours to a window that excludes now. Confirm no alerts and `outside active hours` in the header.
- [ ] Work past midnight (or set `dayStartsAt` to a minute from now). Today's totals should split cleanly.
- [ ] On macOS, confirm the alert window actually comes to the front over a full-screen app. This is the one place Avalonia + `LSUIElement` might need attention.
- [ ] Set the moving check-in to 2 minutes, click **I'm Moving**, and wait. The Movement Reminder should appear; **Still Moving** should keep `Moving:` counting and bring it back two minutes later.
- [ ] Set exercise suggestions to every 1 minute, click **I'm Standing**, and answer **Still Standing** a few times. Each reminder should show a different suggestion, and the dashboard should show no new movement break.
- [ ] In **Settings…**, change something on each tab in light and dark mode, using only the keyboard. Cancel should change nothing; Save should take effect without a restart.
- [ ] Put a mistake in `settings.json` and relaunch. The Settings window should open and name the line, and the file should be unchanged.
- [ ] Open **About SitStand** from the menu. The version, commit and system should match the build, in both light and dark mode, and the GitHub link should open in your browser.

## Known gaps (deliberate, for v0)

- **Forgetting to click Back to Sitting.** Nothing detects that you returned. Idle-input detection (`GetLastInputInfo` / `CGEventSourceSecondsSinceLastEventType`) is the planned fix — the `MarkAway(from, to)` hook on the tracker already exists for it.
- **Overnight-awake machines.** Gap detection catches sleep; it does not catch "machine on all night, nobody there". Same fix as above.
- **No sound.** Avalonia has no audio; add `NetCoreAudio` or a platform call if a silent window isn't enough.
- **No launch-at-login.** Windows: `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`. macOS: `SMAppService` or a LaunchAgent plist.
- **No goals or streaks.** When they come, prefer "5 of the last 7 days" over consecutive counters — streaks punish sick days.
- **Windows tray overflow.** New icons are hidden by default and there is no API to promote them.

## Roadmap sketch

- **v1** — idle detection, launch at login, CSV export, dashboard polish.
- **v2** — goals, gentle streaks, weekly summary, optional OS toast as a secondary channel.
- **v3** — natural-language layer ("I was walking for the last ten minutes", "how am I doing this week?") implemented as a *command translator* over the existing tracker API. History edits go through a confirmation step and are written as `Backfilled` corrections. The deterministic core never depends on it; the app must work fully offline.

## If this goes beyond one desk

Everything is local and no network call exists in the codebase. Keep it that way by default. A tracker that watches whether someone is at their desk reads very differently when IT installs it than when you build it for yourself — local-only storage, no central aggregation, one-click export and delete, and an explicit opt-in for anything that leaves the machine are the difference between a tool and evidence.

## AI-Assisted Development

SitStand was developed with AI assistance, including help with architecture, implementation, testing, documentation, and code review. Claude was used extensively during development, with ChatGPT contributing to the initial concept, requirements, and design discussions.

All design decisions, code changes, testing, and final project direction were reviewed and directed by the project owner.
