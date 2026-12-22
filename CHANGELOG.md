# Changelog

Each `## <version>` section is shown in the app once after it updates to that version (and all of them under
**Options > About > What's new**), and the Release workflow uses it as the release's notes.

## 0.4.1

- **The server panel never gets stuck on a busy server.** The server's console also prints the server's log as it
  happens, so on a busy server a command's answer could run on and on, and the panel stayed busy (and a scheduled
  restart could stall before it shut the server down). An answer now stops after a few seconds at most.
- **No more .NET crash dialog.** An error nothing expected is shown as a short message, the app carries on, and the
  details go to `errors.log` in the settings folder.
- **One change to the mods at a time.** While mods are being saved, installed, removed or read, Save to game, Undo
  and Play wait (they are greyed out), so pressing Ctrl+S twice or saving during an install can't move the same
  folders twice.
- **Closing doesn't freeze.** Closing with unsaved ticks saves them in the background and then closes; closing while
  mods are being moved waits for them, so no mod is left half moved.
- **The game log follows smoothly.** Following a running game's log reads only what was added since the last look,
  instead of the whole log every few seconds, and filters it in the background.
- **Zipping server logs to share** happens in the background.
- **No waits on a sleeping disk.** Finding the dedicated server (when the server panel or server log window opens,
  the config buttons in Options, starting the server, scheduled restarts and saving the server's log at start-up) is
  done in the background.
- **Server sync's Stop works at once**, even part way through a file on a slow FTP server, and a transfer that stops
  moving gives up after a minute instead of five.
- Closing the server panel while it is still connecting no longer leaves the link open.
- Checking mods for updates on GitHub skips a repository that doesn't answer, instead of failing the whole check.

## 0.4.0

- **Setup.exe that updates like other desktop apps.** Each release now also has `SurvivorsToolkit-<version>-Setup.exe`
  (built with [Velopack](https://velopack.io), the same as ModWright). It installs the app for your Windows user with
  Start menu and desktop shortcuts, no administrator rights needed, and updates it with a separate updater that swaps
  versions after the app has closed and only downloads what changed.
- **A small zip build.** `SurvivorsToolkit-<version>-win-x64-framework-dependent.zip` is a folder build for machines
  with the .NET 8 Desktop Runtime, or where antivirus refuses the large single-file exe. It updates itself from the
  next release's zip.
- The standalone exe still updates itself as before.
- **Save the server's log to files.** **Save the log to files...** in the server panel (or **Tools > Save the
  server's log to files**) keeps the server's errors, warnings and every line in three files a day
  (`errors-`, `warnings-` and `everything-<date>.log`), each one only when it is ticked. A new set starts at midnight
  and days older than the ones you keep (14 unless you change it) are deleted. The log comes from the dedicated
  server's log file on this PC, or from the telnet console for a hosted server, which connects again by itself when
  the server restarts. It can start when the app opens, and `SurvivorsToolkit serverlog` does the same with no window.
- **Share a day of logs.** **Zip it to share** (or the last 7 days) makes a zip of that day's files, shows it in
  Explorer and puts it on the clipboard, ready to paste into Discord or an email.

- **Saved logins.** Server sync and the server panel each have a **Saved login** row: keep a server's details under a
  name (with or without its password, kept encrypted for your Windows account) and pick it next time to fill
  everything in. **Forget** drops one.
- **An app icon.** The exe, the taskbar and every window now show the Survivor's Toolkit cog and wrench.
- **Fewer freezes.** Saving to the game, uninstalling, finding the game and the dedicated server, downloads and update
  checks run in the background, so the window keeps responding during slow disk and network work.

## 0.3.0

- **Tools in the header bar.** SERVER, SYNC, SAVES, LOG, CRASH and TWEAKS sit next to MODS and OPTIONS and open their
  windows in one click (Alt+E, Y, A, L, C, T). Clicking a tab whose window is already open brings that window back
  instead of opening a second copy.
- Tools that need the game say so when it hasn't been found yet.
- On a narrow window the tagline hides so the tabs keep their room.

## 0.2.0

- **Updates install when you close the app.** After **Update now** downloads and checks a new version, pick
  **Restart now** or **When I close the app**. Until then a line at the bottom of the window says it is ready, with a
  **Restart now** link. Unsaved ticks are asked about first, as with any close.
- **Automatic updates (optional).** **Options > About > Download new versions by themselves** fetches a new version
  in the background at start-up and installs it when you close the app, without asking. It is off unless you turn it
  on, and a version you said not to be reminded about is left alone.
- **What's new.** After an update the changes since the version you had are shown once. **Options > About > What's
  new** shows every version.
- **Download through the browser** when this copy can't replace itself (a folder it can't write to, or a build that
  isn't the single-file exe).
- **A faster, smoother window.**
  - Scanning no longer freezes the window: finding the game, working out each mod's side (which walks the mod's
    folder) and looking for its settings files now happen in the background with the rest of the scan.
  - The problem check runs again only when the ticks, the scan or EasyAntiCheat change, not on every filter key,
    sort or colour change. Ticking several mods quickly refills the list once.
  - Typing in the filter box rebuilds the list once you pause.
  - The game's log is read in the background: at start-up for the crash note, and in the log window.
  - The mod and problem lists are drawn double-buffered, so they don't flicker.
  - The exe is compiled ahead of time (ReadyToRun), so the app opens faster.

## 0.1.0

The first release of Survivor's Toolkit, the 7 Days to Die mod manager built on ModWright's Drop Pod.

- **Mods:** enable and disable mods in both Mods folders, install from a zip, folder or link, profiles with share
  codes, problems (XML conflicts, missing requirements, old game versions), server, client or both, notes and colours.
- **Play and test:** EasyAntiCheat on, off or automatic, launch options, the log grouped by mod, a crash helper and a
  warning when the game has been updated.
- **Servers:** a dedicated server on this PC, server sync over a folder or FTP, a telnet panel and admin console, and
  scheduled restarts.
- **Worlds and saves:** backups, restores and a world manager, and an XML tweak builder.
- **Updates:** the app updates itself from GitHub releases, checked against SHA256SUMS.txt.
