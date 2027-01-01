# Changelog

## v0.79.1 — Updates survive a laptop going to sleep

### Fixed
- **Monitoring comes back after an update that was interrupted by sleep.** If a laptop went to sleep while Homebase was
  updating, the Agent service could miss Windows' 30-second start limit. The updater tried once more and gave up, and the
  service stayed off until the next restart of Windows. It now tries up to ten times over about seven minutes or more, and
  says "Update complete" only once the service is running (DECISIONS M-119).
- The updater asks Windows not to go to sleep by itself during an update. Closing the lid still does.

The updater that is already installed does the updating, so this takes effect from the update after this one.

## v0.79.0 — The lit house: a new look for the phone app, the PC window and the website

### Changed
- **One device is one house, and the lights in its windows are its load.** At 23 % CPU, 23 % of the windows are lit; a PC that
  doesn't answer is a dark house. The phone app, the PC window and the website share the same colours, typeface (SUITE) and
  parts. Light theme is day, dark theme is night; the panel with the live figures is dark in both (DECISIONS M-118).
- **CPU, memory and GPU are buildings of 50 windows**, 2 % each, lit from the ground up. Drives and the list's CPU and RAM are a row
  of windows. Orange from 75 % and red from 90 %, as before.
- Notifications and share shortcuts carry the PC's house in its own colour and letter. New app, notification and tray icons.
- **English button labels and headings in the PC window are in sentence case** ("Copy link" instead of "COPY LINK"), and the
  phone page's ENABLE, INSTALL and similar buttons are now in the window's language.
- The message after opening a pairing link on the phone no longer looks like an error.
- The website, the pairing page and the privacy policy have day and night versions. On the front page, press a house to
  switch its lights off.

## v0.78.3 — Choose whether to receive charge reminders from other devices

### Changed
- **Battery Moa charge reminders from other devices are off by default.** To receive them on this phone, turn on
  **배터리 충전 완료 알림** under **설정 → 알림 → 받을 알림 → 다른 기기 알림**. Low-battery warnings still come through.

## v0.78.2 — The phone's pinned notification is 배터리 모아's, with live batteries

The first version published on GitHub since v0.76.0; v0.77.0, v0.78.0 and v0.78.1 only went to Play testing.

### Added
- **Batteries are live while the pinned notification is on.** The phone tells your PCs as soon as its level or charger
  changes, and takes the other devices' values when the screen turns on and every minute while it stays on. It was about
  every 15 minutes. A device whose own notification is off still reports about every 30 minutes (DECISIONS M-117).

### Changed
- **The notification reads like the 배터리 모아 app's:** "내 기기 3대" over "태블릿 18% · S24 95% ⚡", with this phone in it and no
  times or "연결됨". Connected PCs without a battery follow by name. Turn it on in 설정 › 다른 기기 › 내 기기를 알림창에 고정 (M-117).
- For the maintainer: `sign-release.ps1 -Unattended` signs a release with a password saved on the signing PC, and only the
  commit it was given, with files that all came from CI (M-116).

## v0.78.1 — The pinned phone notification is titled 연결된 기기

### Changed
- **The phone's pinned notification is titled "연결된 기기"** instead of "연결됨: " and the PC names, since phones and tablets
  are in it too. The connected PCs' names are in the text, also while it is folded (DECISIONS M-115).

## v0.78.0 — The pinned phone notification names the connected PCs

### Changed
- **The phone's pinned notification lists connected PCs, not only devices with a battery.** Its title is "연결됨: " and the
  names of the PCs that answer now, like KDE Connect's; a desktop never showed up before. The batteries are under it
  (DECISIONS M-114).
- Unfolded, each connected PC has its own line, then the phones and tablets. A PC that doesn't answer isn't shown, nor is
  its battery (M-114).
- The switch in 설정 › 다른 기기 is now called "연결된 기기를 알림창에 고정". If it was on, it stays on.

## v0.77.0 — Other devices' batteries pinned in the phone's notifications

### Added
- **The phone app can keep one silent notification with the batteries of your other devices:** phones, tablets and laptops
  of the group, the emptiest first. Turn it on in 설정 › 다른 기기. It comes from the 배터리 모아 app, but needs no second
  app or pairing: the values are the ones the PCs already pass on (DECISIONS M-113).
- Each value has the time it was reported, since it isn't live. While the notification is on, the phone asks its PCs about
  every 15 minutes instead of 30; Android may stretch that while the phone sleeps (M-113).

## v0.76.0 — Phones and this device are cards like the PCs

### Changed
- **On the phone app's first screen every device is the same kind of card.** Another phone or tablet used to be a smaller
  plate in another colour, which looked as if it were not part of 내 기기. How old its state is ("17분 전 보고") now says that
  it isn't live (DECISIONS M-112).
- **The count at the top is PCs only: "PC 2/2 온라인".** A phone with the app closed reports about every 30 minutes, so it
  nearly always counted as offline though nothing was wrong with it (M-112).
- **A phone between two reports has a grey lamp, not a red one.** Red is left for a PC that stopped answering (M-112).

### Added
- **The device you are holding is in the list too,** last, tagged "이 기기". Its state is read on the spot, and pressing it
  opens the same detail as the other devices (M-112).

## v0.75.1 — Saving settings no longer runs PowerShell as administrator

### Changed
- **The administrator prompt for saving settings or the Telegram bot token now says "Homebase Updater",** from an unknown
  publisher, instead of Windows PowerShell. It is the same small program that installs updates (DECISIONS M-111).

### Fixed
- **Programs in your user folder can no longer slip their code into the administrator step of saving settings** through a
  PowerShell module. Updates were closed to this in v0.75.0 (M-111).
- **The Telegram bot token is no longer on a command line while it is being saved,** where other programs on the PC could
  read it. It isn't written to a temporary file either (M-111).
- **When saving settings fails, the tray says so and names the log.** It used to say the administrator prompt was declined.
- **Settings are found on PCs whose ProgramData folder isn't on C:.** They were always looked for under `C:\ProgramData`,
  outside the folder Homebase protects. Such a PC needs its settings entered again (M-111).

## v0.75.0 — Updates are accepted only with the developer's signature

### Changed
- **The PC installs an update only when it is signed with the developer's own key.** The key is kept offline, not on
  GitHub, so someone who takes over the GitHub account or the build can no longer get code onto your PC through an update.
  This covers the tray and Telegram's `/update`. The step up to this version is still checked the old way, by checksum
  (#78, DECISIONS M-110).
- **The administrator prompt for an update now says "Homebase Updater", from an unknown publisher,** instead of Windows
  PowerShell. Updates are installed by a small program of our own that checks the signature again on its own copy of the
  package (M-110).

### Fixed
- **Programs in your user folder can no longer slip their code into the administrator step of an update** through a
  PowerShell module (M-110).
- **The tray comes back when an update fails.** It stayed closed until the next sign-in.

## v0.74.9 — Security: supported .NET, patched SQLite, honest permission prompts

### Changed
- **A Claude Code command too long to show whole on the phone is asked on the PC.** It used to be cut, with Allow still
  offered. The same goes for connector (MCP) calls. File edits are still shown in part, and say how much is left out
  (DECISIONS M-109).

### Fixed
- **The command always comes first in a permission prompt.** Claude's own description came before it, so a long one could
  push the command out of the notification. Hidden and text-reversing characters are now spelled out, a long command says
  how long it is, and one that runs outside the sandbox says so (M-109).
- **Runs on .NET 10.** .NET 9, which ships inside Homebase, stopped getting security fixes on 2026-11-10 (M-109).
- **SQLite updated** past a memory corruption bug (GHSA-2m69-gcr7-jv3q).
- **A device that isn't paired can no longer hold the phone connection open** by sending a request very slowly; it is
  refused before the request body is read.
- **Push addresses that lead back into the local network through IPv6 are refused,** and a device's name can no longer
  carry line breaks or hidden characters into logs and notifications.

## v0.74.8 — The Telegram bot token is no longer readable by everyone on the PC

### Changed
- **The tray's Telegram test needs the phone connection, or a token entered in the last 10 minutes.** The tray itself can
  no longer read the stored token. Otherwise it says so and suggests sending `/ping` to the bot (#78, DECISIONS M-108).

### Fixed
- **The Telegram bot token is kept where only the service and administrators can read it.** It was a machine environment
  variable, which every account and program on the PC could read. The service moves an existing token by itself at its next
  start and removes the variable, so Telegram keeps working. Programs already running keep the old variable until you sign
  in again; if other people use the PC, get a new token from @BotFather to be safe (#78, DECISIONS M-108).

## v0.74.7 — Notifications only from this PC's Homebase user

### Changed
- **A standard Windows account has to be registered once before its notifications are forwarded**, when the phone
  connection was never turned on on that PC. Administrator accounts and PCs with the phone connection on need nothing.
  The dashboard and Settings › Notification forwarding say when this applies; pressing Apply there registers the account.
  A new install registers the account that is signed in (#78, DECISIONS M-107).

### Fixed
- **Another account signed in on the same PC can no longer add fake notifications or block the real ones.** Until the
  phone connection was turned on, the service took notifications from anyone signed in to the PC. Now only the registered
  Homebase user can send them, or the PC's administrators while no one is registered (#78, DECISIONS M-107).

## v0.74.6 — Connection codes go only to the PC that made them

### Changed
- **Linking by the 24 words over Tailscale needs v0.74.6 or later on the PC that shows them.** An older PC can't prove
  that it made the code; update it, or paste its link instead. On the same LAN nothing changes, and a PC still on an
  older version can type a new PC's words as before (#78, DECISIONS M-106).

### Fixed
- **A connection code can no longer be picked up by another device on the tailnet.** The words only hint at which PC they
  belong to, so a device posing as it could have been sent the one-time code. The PC now has to prove that it made the
  code first, in a way that passing the question on to the real PC doesn't get around (#78, DECISIONS M-106).

## v0.74.5 — Introduced phones can't approve for Claude

### Changed
- **A phone that another PC introduced no longer answers Claude Code permission prompts.** The group connects a phone to
  its other PCs by itself, so one compromised PC could have introduced a "phone" of its own and pressed Allow. Such a phone
  isn't sent the prompt and its answer is refused; everything else works as before. To answer from it, scan that PC's own
  QR code once. The phone's notification settings name the PCs this applies to, and Settings › Phone on the PC marks the
  phone. Phones paired before this version keep answering: the PC didn't record how they came in (#78, DECISIONS M-105).

## v0.74.4 — A PC taken out of the group stays out

### Fixed
- **A PC taken out of the group no longer comes back by itself.** A phone still connected to both PCs linked them again
  within minutes, with no code typed, also after Homebase was installed again on that PC. Now only a new link, QR or
  connection code brings a PC back. It stays out for good, not just for a week (DECISIONS M-104). Update the PCs that
  stay in the group; a PC that already came back has to be taken out once more.
- **Letting a PC back in by hand holds in groups of three or more.** Another PC's older removal could take it out again
  a few minutes later (M-104).
- **Taking out a PC that is switched off or uninstalled reaches the whole group,** even when this PC restarted since it
  last heard from it (M-104).

## v0.74.3 — Hardening: finding PCs, memory alerts, SD cards, installers

### Added
- **Memory alerts also watch committed memory** (RAM plus page file promised to programs). When it runs out, programs
  close even with RAM still free — this is what used to take the tray down. At 90 % (`advisorAlerts.commitPercent`) it
  counts like short RAM: the automatic alert goes out and no AI model is loaded (#58, #180, DECISIONS M-103).
- **Telegram: `telegram.allowedUserIds` limits who can give commands** in an allowed chat. Empty means anyone in it, as
  before; with a group chat allowed and no list, the Agent log warns (#78).
- **`/diagnostics` says whether the tray starts at sign-in,** including when it was turned off in Startup apps — then
  notification forwarding stops after the next sign-in (#58).
- **Settings › Phone offers TURN ON for LAN when no path is open,** for PCs that only used the Cloudflare Tunnel before
  v0.67.0 (#159).

### Fixed
- **A connection code finds the other PC on networks wider than a /24.** After this PC's own /24 and Tailscale, the rest
  of its /22 is asked too, about 12 seconds more when nothing answers (#58, DECISIONS M-103).
- **Phone app: an SD card put in or taken out reaches the PCs within seconds, app open or not** (#162).
- **The desktop meter no longer stalls while Explorer is busy** as it goes on the desktop, and changing only the display
  scale while it is being moved puts it back (#175, #177).
- **Phone app: "문제 신고" opens a form** with the versions filled in, and the license list names ExifInterface and, in
  the Play build, Google Play In-App Updates (#58).
- **`install-service.ps1` and `register-startup-tray.ps1` keep an install in another folder** where it is, and take
  `-InstallDir` (#58).

## v0.74.2 — Hardening: AI advice, desktop meter, phone app

### Added
- **The desktop meter can be moved with the keyboard.** While it is lifted (**위치 옮기기**), the arrow keys move it (a
  pixel at a time with Shift), Enter puts it down and Esc leaves it where it was. A small card beside it says so (#177).

### Fixed
- **The desktop meter follows its monitor, not the monitor's name.** Windows deals out `DISPLAY1`, `DISPLAY2` again when
  monitors are plugged in or swapped, and the meter could end up on another one. A spot saved from now on names the
  monitor itself; a change of screens while it is lifted puts it back instead of saving a spot that no longer fits, and a
  fast drag keeps hold of it even when another window stays in front (#177).
- **An unknown meter setting no longer resets the rest.** After going back from a newer version, one choice this version
  doesn't know turned the meter off and forgot everything else; now only that choice falls back (#175). Going on the
  desktop also asks Explorer to split off the wallpaper only when it hasn't yet, so a slow Explorer holds the meter up
  less often.
- **The AI model leaves memory right after event-log notes,** instead of staying for `keepAliveMinutes`. The log now says
  whether a note is missing because memory was short or because the LLM failed, and how (#180).
- **Advice you ask for while memory is short says what it cost.** It is still given, but the model is unloaded right
  after, and the reply ends with a note to close the largest apps before asking again (#180, DECISIONS M-101).
- **The same notification on two phones is relayed once.** An app signed in on both a phone and a tablet notified both, and
  each copy was pushed to the other, spending the push server's limit twice (#170, DECISIONS M-101).
- **A desktop on a USB UPS no longer shows a battery** (#172).
- **Phone app: watts on battery for phones that report current in mA.** The unit is learned from a charge and kept (#172).
- **Phone app: a USB drive is not shown as the SD card,** a slow or failing card no longer holds up the phone's report, and
  a card put in or taken out is reported within seconds while the app is open (#162).
- **Phone app: a PC with no path left says to connect again with its QR code,** instead of "check the Wi-Fi" — the case for
  PCs that were only reached through Cloudflare Tunnel before v0.67.0 (#159).
- **Phone app: a busy app keeps its daily count** after thirty other apps push it off the list, so turning it on still
  warns (#170). "방금" now means under 45 seconds on the phone and the PC alike (#163).
- **Installer: Explorer redraws icons when setup ends,** so a pinned Homebase doesn't keep the old one (#157).

### Security
- **Wrong pairing codes no longer keep a group's own devices out.** Ten wrong codes in five minutes still lock the QR code,
  but a one-time group introduction goes through (#78).

## v0.74.1 — No AI model load when memory is short

### Fixed
- **Automatic PC-health advice no longer makes a memory shortage worse.** When memory passed its limit, the Agent asked
  the local AI for advice, and loading the model took several more GB (about 5.4 GB for `qwen3.5:4b`, also when it runs
  on an NVIDIA GPU), which could push the PC into freezing. A memory shortage now sends the alert with a short fixed tip
  and leaves the AI alone; for CPU, disk and temperature the advice comes as before, and the model is unloaded right
  after instead of staying for `keepAliveMinutes`. Event-log alerts likewise come without the AI note while memory is
  over the limit (`advisorAlerts.memoryPercent`). Advice you ask for is unchanged (DECISIONS M-100).

## v0.74.0 — Move the desktop meter

### Added
- **The desktop meter can be moved anywhere, on any screen.** Settings › 작업표시줄 › **위치 옮기기** lifts the meter
  off the desktop; drag it where you want it and let go, and it goes back under the icons there. A right-click, or a
  minute untouched, leaves it where it was; **위치 처음대로** puts it back in the bottom-right corner. The spot is kept
  as the screen and a share of its room, so it stays on screen when the resolution or scale changes (DECISIONS M-99).

### Notes
- A screen that is no longer attached falls back to the primary one.

## v0.73.0 — PC status on the desktop

### Added
- **The PC status meter can sit on the desktop.** A third place next to "on the taskbar" and "above the clock":
  **바탕화면에 두기** puts the meter in the desktop's bottom-right corner, under the desktop icons, as if it were part
  of the wallpaper — windows cover it like the wallpaper, and Win+D shows it. Settings › 작업표시줄 › 배치, or the
  meter's right-click menu › 배치 (DECISIONS M-98).

### Notes
- On the desktop the meter takes no clicks (the icons lie over it): its menu and settings are in Settings › 작업표시줄
  and the tray menu. If Windows' wallpaper window can't be found, it floats above the clock and says why, trying again
  every minute.

## v0.72.1 — Hardening: push limits, screen control, linked PCs

### Fixed
- **A spent ntfy.sh daily quota is waited out instead of retried every hour.** A 429 used to pause a phone's pushes for
  at most an hour, so the PC knocked again every hour and logged the same warning until the quota came back; it now
  waits the Retry-After the server gives, up to a day (#170).
- **"Push server limit" is told apart by its kind, not its wording.** Clipboard and file sends learn a rate limit from
  the push channel's failure kind, so a change in the error text can't turn it back into "check the ntfy app" (#170).
- **Screen control: one adb step at a time.** [화면 제어] and the settings tab's pairing and connecting no longer run
  `adb connect`/`disconnect` together and drop each other's connection; a second click while one is connecting brings
  the opened window forward instead of starting another. Finding scrcpy and adb no longer runs on the window's thread,
  the settings tab asks `scrcpy --version` only when scrcpy.exe changed, and a device's last result line ("couldn't
  reach the device") goes after 3 minutes instead of reading as the state hours later (#166).
- **A laptop's battery that can't be read never stops the live view.** Any failure reading it leaves the watts out;
  before, an unexpected one could stop the PC page's GPU and drive updates (#172).
- **The tray's fallback icon is the current app icon** (the carbon tile and amber house), for the rare case its
  icon file can't be loaded (#157).
- **Phone app: notification counts are written now and then, not per notification.** The per-app daily counts behind
  the busy-app warning (v0.71.0) were saved on every notification — thousands of writes a day on a busy phone; they are
  now kept in memory and saved on a new app, a new day or every 5 minutes (#170).
- **Phone app: the group's names match phones by the same key the PC uses.** Lower-casing differed for a few letters
  (Turkish İ, a final Σ), so a phone with such a name could miss its alias; both now follow one shared fixture (#168).
- **Phone app: a PC deleted while a report to it was on its way stays deleted.** Its devices no longer come back under
  the empty list without a PC above them (#163).

### Security
- **A linked PC's paths of the Cloudflare kind never leave `hubs.json` any more,** so no reader can send a PC's token
  along one; and the Cloudflare Tunnel settings an older version left in `appsettings.json` (with the tunnel token) are
  removed when the Agent starts (#159, DECISIONS M-87).
- **A group removal dated far in the future is refused,** and a PC taken out of the group forgets its own removal once
  it has dropped its links, so neither can keep a device out after it is paired again by hand (#78).
- **What a linked PC sends is bounded:** an answer over 16 MB is refused, and a relayed notification is cut to the
  limits a phone's own notification has (#78).

### Notes
- Logs: the phone app logs a group introduction that failed, and when the group's alias table changed (a count only);
  the PC logs why it refused or failed an introduction (#163, #168).

## v0.72.0 — Charging speed in watts

### Added
- **Charging power in watts, on phones and laptops.** A phone's page on the PC shows **충전 전력 18.4 W** while it
  charges (**소비 전력** on battery), and the device list reads "배터리 76% ⚡ 18.4 W". The phone app works it out from
  the current and voltage Android reports, settling the units and the sign itself since phones disagree on them
  (DECISIONS M-97).
- **A laptop reports its battery.** A PC with a battery now sends its charge, whether it is on AC power and the watts
  going in or out (Windows' battery driver, `root\WMI BatteryStatus`). The PC's page and its live view end with
  "배터리 64% · 충전 45.2 W" (or "소비 12.3 W" on battery), updated every 2 seconds while you watch; the phone app shows
  the same on the PC's live screen, in 내 기기 and on a device's detail sheet.
- Protocol: presence and `/api/v1/devices` carry `batteryW` (watts into the battery, negative out of it, ±300 W);
  the live snapshot's `hardware.battery` is `{pct, plugged, powerW}`. Older apps and PCs ignore both.

### Notes
- The figure is what the battery takes, not the charger's rating: with the screen on, part of the charger's output
  runs the device, so a 25 W charger may show 15 W. Near full it drops as charging slows; a full battery shows none.
- A phone reports about once a minute while the app is open (pull to refresh for a new reading), so its watts are a
  snapshot. A desktop PC without a battery reads nothing extra.

## v0.71.0 — Busy apps stay home, and a push limit says so

### Changed
- **Busy apps start out excluded from phone notification forwarding.** App stores' update chatter (Droid-ify, Neo Store,
  F-Droid, Aurora Store), System UI, the Google app and a charging monitor are now off by default in 설정 › 다른 기기 —
  hundreds of their notifications a day, each pushed on to every other phone, used up ntfy.sh's daily allowance (counted
  on the receiving side, so phones on one Wi-Fi share it). A phone that already chose apps gets these turned off once; turning one back on sticks (DECISIONS M-96).
- **Turning on a busy app asks first.** An app that is one of the above, or that posted 50 or more notifications in a
  day, shows a dialog saying it may push the PC over the push server's limit, which then holds back every notification
  and clipboard/file push for a while. The list shows "하루 N건" beside such apps.

### Fixed
- **A push the server rate limited says so.** When ntfy.sh answers 429, sending clipboard text or files to a phone
  now reads "푸시 서버의 전송 한도를 넘었습니다 — 잠시 뒤 다시 보내세요" instead of telling you to check the phone's
  ntfy app; the notification center says "푸시 서버 전송 한도 초과". `POST /api/v1/clip` relays report the new
  `push_limited` code (older apps show it as a failure, as before).

### Notes
- Messengers (KakaoTalk, Telegram, Slack, …) stay on: forwarding is for them. If one is busy enough to hit the limit,
  turn it off in the same list.

## v0.70.1 — Names given on a PC show on the phone too

### Fixed
- **A phone or tablet named on a PC shows under that name in the phone app.** The group has shared its aliases since
  v0.38.0, but the phone app only used the ones for its own PCs: another phone seen through a PC (내 기기, its detail
  sheet) kept the name it reports — a tablet named Y700 on the PC's dashboard still showed its old name on the S24. The
  app now keeps the group's whole table and finds a device the way the tray does (a phone by name and model, a PC by its
  id); the detail sheet adds the reported name under an alias, as the dashboard does (DECISIONS M-95).

### Notes
- A name set on a PC reaches the phone with the next group sync: within about 10 minutes while the app is open, at once
  on pull to refresh. Senders of relayed notifications still show the name the device reports.

## v0.70.0 — Control an Android device's screen from the PC

### Added
- **Screen control (Settings › 화면 제어).** Turned on per Windows user (off by default), a phone or tablet paired with
  this PC gets a **[화면 제어]** button on its device page: the tray finds the device over USB, wireless debugging or an
  address the user opened with `adb tcpip`, checks it is the same model the app reports, and opens scrcpy in a window
  titled after the device (keys typed through the device's own keyboard so Korean works, sound left on the device).
  A second click brings that window forward; it closes with the tray (DECISIONS M-91~M-93).
- **scrcpy installs from the tab.** Homebase doesn't bundle scrcpy: it looks on PATH and in winget's folder, and
  **[scrcpy 설치]** runs `winget install Genymobile.scrcpy` for this user (no administrator). One adb serves both — the
  Android SDK's when there is one — so a second adb never kills the developer's adb server.
- **Pairing in the tab.** The IP:port and 6-digit code from the device's "Pair device with pairing code" screen pair this
  PC; **[연결]** connects to the address on its wireless-debugging screen. The tab also says how to keep it to your own PCs.
- The phone app reports its Wi-Fi address, its Tailscale address and whether USB debugging is on; the device page shows
  **USB 디버깅 켜짐/꺼짐**.

### Security
- Only the tray starts it, on the user's click — nothing from the Agent, the phone API, another phone or another PC — and
  the device lets in only PCs it approved itself; Homebase never copies a PC's adb key, never turns on `adb tcpip` and
  keeps adb's server on 127.0.0.1. The new addresses stay with the PC the phone reports to: they are left out of
  `/api/v1/devices` and the `/api/v1/presence` answer (M-92, M-93).

### Notes
- Starts, ends and failures are written to the tray log (`ScreenControl`); a notification-center entry and QR pairing are
  in BACKLOG. Checked on a Lenovo tablet over USB; wireless pairing and Korean input still need a check on a device.

## v0.69.1 — One device list in the phone app

### Changed
- **내 PC and 다른 기기 are one list, 내 기기.** The phone app's first screen lists the PCs it is paired with and, right
  below them, the group's devices it sees through a PC (other phones, PCs not paired yet), under one heading with one
  count; the online chip at the top counts both. The cards keep their shapes — a paired PC has its live gauges and
  menu, a device reached through a PC says which PC passed it on and opens its last report (DECISIONS M-90).

### Fixed
- The device detail sheet no longer slides up under the status bar: on a long report its drag handle sat on the clock.

## v0.69.0 — Press a device under 다른 기기 for its details

### Added
- **The phone app's 다른 기기 cards open a detail sheet.** A phone shows everything it last reported to the PCs — battery
  (with temperature, health, charger and time to full while charging), uptime, heat, memory, storage and SD card meters, network
  with Wi-Fi speed and signal, Android version, model, power saving, Do Not Disturb, notification forwarding and app
  version — and which PCs passed it on and when. The PC already sent all of this (the tray's device page shows it);
  the app used to keep only battery and network (DECISIONS M-89).
- A PC that is still under 다른 기기 (this phone is not paired with it yet) shows its CPU, memory, uptime, Windows
  version and Agent version, with a note that the group pairs it directly soon — it then moves up to 내 PC with the
  live view — and that pulling the list down retries now.

### Notes
- Phones have no server, so another phone's detail is its last report (about every minute while its Homebase app is
  open, about every 30 minutes otherwise), not a live view. Nothing changes on the PC or in the protocol.

## v0.68.0 — A phone's SD card shows on the PC

### Added
- **SD card space.** When a phone or tablet has an SD card in it, the app now reports the card's used and total space
  alongside the internal storage, and the PC's device page shows it as a third bar, "SD 카드", under 메모리 and 저장공간
  (DECISIONS M-88). Phones without a card, and phones on an older app, look as before.

### Notes
- The app measures the first removable volume that is mounted, through its own folder on that volume, so no storage
  permission is needed. An SD card set up as internal storage (adopted storage) is already part of 저장공간 and is not
  shown twice. A USB drive plugged into the phone counts as removable too and shows in the same row when no SD card is
  in.
- The new values arrive with the phone's next report (within a minute while the app is open).

## v0.67.0 — Phones reach a PC on its own network or over Tailscale only (the Cloudflare Tunnel is gone)

### Changed
- **The Cloudflare Tunnel path is removed.** A phone or another PC now reaches a PC on the same Wi-Fi (LAN, pinned TLS)
  or over Tailscale, and nothing else: the PC no longer starts `cloudflared`, and its API is not reachable from the
  internet at all (DECISIONS M-87). Away from home, **keep Tailscale on in the phone** — without it the live view,
  sending to the PC, receiving files and folders and remote commands can't reach the PC. Push notifications, and text
  a PC sends to the phone's clipboard, still arrive as before.
- Settings › Phone on the PC lists two paths, LAN and Tailscale. The tunnel checkbox, token and hostname fields and the
  cloudflared install button are gone; pressing APPLY also removes the old tunnel settings (any tunnel token
  included) from the PC's configuration.
- The phone drops any Cloudflare path it has stored or an older PC still offers. A PC or phone that could be reached
  **only** through a Cloudflare address has to be connected again with the QR code or link.
- A PC answers `/api/v1/info` with its name to any caller on its own networks again (the anonymous, nameless answer
  was for requests coming in through the tunnel).
- Kept folders on the phone lose the "LAN·Tailscale only" switch (every path is one now), and file transfers no longer
  show "Cloudflare 경로 — 느릴 수 있음".

### Notes
- A PC that had **only** the Cloudflare Tunnel turned on (LAN and Tailscale off) has no path after the update: turn on
  LAN or Tailscale in Settings › Phone and press APPLY. The settings screen says no path is open until then.
- An old tunnel token stays in the PC's configuration (readable only by SYSTEM and Administrators, and no longer used)
  until APPLY is pressed once in Settings › Phone.
- `cloudflared` installed earlier stays on the PC; uninstall it from Windows if nothing else uses it.
- End-to-end sealing of clipboard text, files and remote commands with the key each device agreed with each PC stays:
  it also protects against a leaked token or another paired PC.

## v0.66.1 — A new app icon

### Changed
- **Homebase has a new icon**: a rounded amber house with soft depth and a light in its doorway, on the carbon tile,
  drawn with Codex. It is the same mark everywhere: the phone's launcher icon (with a one-colour layer, so Android 13+
  themed icons tint it instead of showing a generic one), the phone's notification icon, the PC's tray, windows,
  taskbar and Start menu (a simplified version at 16–24 px, so it stays readable in the tray), and the website's tab
  icon and share picture.

## v0.66.0 — Hardening: sends, kept folders, undo and push signatures

### Fixed
- **The one-line installer (bootstrap.ps1) no longer stops at "checksum is missing".** GitHub serves the checksum as
  binary, so PowerShell read it as numbers, and every install by README method B stopped there from v0.60.2 on (#154).
- **Running setup again over an installed PC stops the service and closes the tray before copying**, so a copy can no
  longer stop half way and leave old and new files mixed (#128).
- **A send started in the Homebase window reports only on the Devices page.** The message no longer covers the
  notification center or Settings; leaving the page (or hiding the window) takes it away, and an outcome that arrives
  meanwhile comes as a tray balloon. An earlier send finishing late no longer replaces a newer send's "Sending…" (#139).
- **Files sent from the Homebase window say how each device fared in the window too**, once every device has answered,
  instead of only in a tray balloon (#139).
- **Ctrl+V on the Devices page leaves any text field alone** (password boxes and editable lists included), and a big
  copied picture is encoded off the window's thread, so the window doesn't stall (#139).
- **What a start of Homebase is for is read from its first argument only**, so one option can no longer be taken for
  another (#139).
- **Kept clipboard text whose store was damaged is no longer dropped silently**: the damaged file is kept aside, the
  tray says so, and a [Copy] that finds nothing says why (already copied, expired, damaged, busy) (#136).
- **Threads Archiver is found under its installed name too** (or by its product name), so "Archiver isn't running"
  doesn't show while it runs (#136).
- **With several users signed in, quick text answers "on the PC" when any of them put it on the clipboard**, not
  whichever tray answered first (#136).
- **Old connections hidden after a phone was reinstalled stop getting notifications once quiet for a week**: their push
  endpoint only used up the quota they share with the new one. A second phone of the same name that was only out of
  reach keeps getting them meanwhile; path updates still go to all, and one that reports in again is heard again (#123).
- **Clearing one sender in the notification center also clears what that device sent under an earlier name** (#141).
- **Kept folders: OneDrive folders are no longer taken for links** wherever they show as reparse points, and folders
  sent as a bundle skip only real junctions and symbolic links (#145).
- **Two phones keeping the same folder no longer start each other over** while paging through it (#143).
- **A file that can't be opened stays left out for its hour after the tray restarts**, instead of failing the first
  batch again (#143).
- **Folder receiving picks up again after a long time offline** on the phone: besides waiting for mobile data, it also
  rechecks every 30 minutes with no network condition, so Wi-Fi-only tablets don't miss it (#143).
- **Dated photos aren't fetched again when a folder is picked again** (#148). The phone remembers the copies it dated and
  takes them over before fetching. Media scans now run while the next file is fetched instead of after each one.
- **Quick send keeps its rate limit when several sends start at once**, and choosing "another device" on a failed quick
  send clears that failure notification (#136).
- **Taps on one phone notification can no longer open or answer another** (#141).

### Changed
- **A notification deleted with × in the PC's notification center can be brought back** for a few seconds with Undo
  (#141).
- **Undoing a delete in the phone's notification center survives leaving the screen**: coming back within two minutes
  offers it again (#141).
- **AI advice cut off at its length limit says so** at its end, wherever it is read (#131).
- **The model download shows the whole model's progress**, not one file's at a time, and says that leaving the screen
  cancels it (#134).
- **Kept folders say how many files were deleted on the phone** (#143). Those aren't fetched again unless the PC's copy
  changes, and they no longer count as conflicts; only a copy actually written beside another one does.
- **A long custom command gets a row of its own** on the phone's remote command panel, and labels show up to three
  lines (#123).
- **The phone explains why a private push server can't be used** (#128). Push settings warn when the push server is on a
  private, local or tailnet address, and the PC's refusal names the host: it only sends pushes to a public https push
  server.

### Security
- **A PC known to sign its pushes can no longer be impersonated by another PC** (#128). The phone now remembers each
  PC's Agent version when it reaches it, and once that is v0.60.2 or newer (every push signed), an unsigned push under
  that PC's name is dropped. PCs whose version the phone doesn't know yet, or older ones, are still heard as before;
  approval prompts always needed the signature (DECISIONS M-85).
- **Old (v1) pairing codes keep only the addresses the phone may reach without TLS** (#128). A host it would refuse
  cleartext to, such as a custom MagicDNS domain, is left out and the 100.x address is kept.
- **A PC asking another PC for a phone introduction code is logged** with its name and id on the PC that issues it
  (#128).

### Notes
- Files only in OneDrive's cloud ("free up space") stay in kept folders as before: fetching one has OneDrive download it
  to the PC first (DECISIONS M-86).

## v0.65.5 — The PC status above the clock gives way to the pointer and the typing cursor

### Changed
- **The PC status floating above the clock now fades as the pointer or the keyboard cursor comes near**, and is gone
  when either is right on it, so whatever you are typing or pointing at underneath shows. It starts fading about
  48 pixels away and gets fainter the closer they get; it comes back as they move off. The keyboard cursor is the one
  of the app in front, for apps that tell Windows where it is (Windows text boxes, and Qt apps such as Telegram,
  Chromium and Electron apps). Before, only the pointer right over it made it fade, and only part way.

## v0.65.4 — The PC status above the clock fades under the pointer

### Changed
- **The PC status floating above the clock fades while the pointer is over it**, so the clock and the desktop behind it
  show through. It already let clicks through; now it no longer hides what is underneath either. It comes back as soon
  as the pointer leaves. On the taskbar itself nothing changes (it still shows the detail card).

## v0.65.3 — The PC status above the clock shows over Remote Desktop

### Fixed
- **"PC status on the taskbar" never appeared in a Remote Desktop session** when it floated above the clock (chosen, or
  because the taskbar had no room left). It steps aside for full-screen apps, but Windows can report "a full-screen app is
  running" with none open — it did all through a Remote Desktop session. It now hides only for a game or presentation Windows
  names, or when the window in front really covers the main screen, taskbar included.

## v0.65.2 — The tray talks only to the Agent's own pipes

### Security
- **The tray talks only to the Agent's own pipes** (#78). Another local account, or a program running as you, could
  create a pipe under the Agent's name while the Agent restarted and receive toasts and window titles or answer phone
  approvals. The tray now checks that the pipe belongs to LocalSystem or Administrators — the Agent's — and refuses
  any other (logged in `tray.log`), and no longer lets the pipe's server act as you (identification level only).
- **nvidia-smi is run only from the driver's folders** (`System32`, then `NVIDIA Corporation\NVSMI`), never found
  through PATH: the Agent runs as SYSTEM, so a PATH folder ordinary users can write to could have run their program (#78).

### Fixed
- **Uninstall can no longer leave Claude Code's `settings.json` cut short.** Taking the approval hook out now writes
  the new contents over the old before shortening the file, and puts the original back if a write fails (#128).
- **Which of two phone entries paired at the same instant counts as the old connection** no longer depends on the
  list's order (#123).
- **Phone: two folder checks at once can't swap a photo's date-fixed copy**: each uses its own temporary file (#148).

## v0.65.1 — Kept photos show under the day they were taken

### Fixed
- **Photos from a kept PC folder showed under today in Google Photos and the gallery.** A file is written under a
  hidden temporary name and renamed when its hash matches, and Android doesn't read a file again when it is renamed,
  so the photo's EXIF date was never read. Each file is now handed to the media scanner once it is in place.
- **Photos whose EXIF date carries no time zone** (most Galaxy camera photos: no `OffsetTimeOriginal`, no GPS time)
  still got no date: Android dates a photo by EXIF only when it can tell the zone, and a fresh copy's own time is
  today. Such a JPEG's copy on the phone gets `OffsetTimeOriginal` set to the phone's zone at that moment; nothing
  else in it changes, and the PC's file never does (DECISIONS M-84).
- **Copies received before this** are looked over once, at the next check: undated JPEGs nobody changed get the zone
  the same way, and every copy is scanned again. Nothing is fetched again.

### Notes
- A photo with no EXIF date at all still shows under the day it arrived.
- Google Photos treats a copy that got the zone as a new file: if it already backed up the old copy, it may back up
  the new one too. Its date can't be changed from the phone's side.

## v0.65.0 — PC status on the taskbar

### Added
- **CPU, memory, disk, GPU and network on the taskbar.** Settings › 작업표시줄 (or the tray menu's "작업표시줄에 PC
  상태 표시") puts a small meter just left of the notification area, updated every second. Three looks to pick from:
  two lines (percentages over the network rates), one line, or mini bars; values of 90% and more turn orange. The
  meter keeps one width while its numbers change. Off by default, per Windows user, no administrator needed
  (DECISIONS M-83, docs/TASKBAR_METER.md).
- **Click the meter to open this PC in Homebase; hover for a card** with memory used, the busiest disk and both
  network rates; **drag it** along the taskbar to move it; **right-click** to change what it shows, its look and
  where it sits, or to hide it.
- **Above the clock instead**, if you prefer: a see-through meter in the bottom-right corner that lets clicks through
  and steps aside for full-screen apps. A meter meant for the taskbar goes there by itself when it can't sit on the
  taskbar — the taskbar is on the side of the screen, Windows didn't let it on, or there is no free space between
  Windows 11's centred app buttons and the notification area — and Settings says why.

### Changed
- **The tray declares Windows 8 to 11 in its manifest** (`app.manifest`): Windows allows a see-through child window,
  which the meter on the taskbar is, only to apps that do. Nothing else changes (same `asInvoker`, no DPI setting).

### Notes
- Windows has no API for adding to the taskbar any more (Windows 11 dropped desk bands), so the meter joins the
  taskbar's own window, as TrafficMonitor does. A large Windows update could move things; the meter then floats above
  the clock until Homebase catches up. It reads only this PC's totals (about 2 ms of one core a second here) and
  never starts the per-process sampling the phone's live view uses.

## v0.64.1 — Leave out dot folders when keeping a PC folder on the phone

### Changed
- **Folders and files whose name starts with "." are left out** of a folder kept on the phone, at any depth. Apps keep
  their own data in such folders beside the files they manage (a photo archiver's `.moa` with its databases and
  thumbnails, `.git`), and phones, macOS and Linux treat them as hidden anyway; Windows doesn't mark them hidden, so
  they used to come over. Copies the phone already got are treated like files deleted on the PC: kept unless
  "PC에서 지운 파일 지우기" is on (DECISIONS M-82).

## v0.64.0 — Keep a PC folder on the phone

### Added
- **Keep a PC folder on a phone ("폴더 보내기", one way).** In Settings › 폴더 보내기 on the PC, add a folder and tick
  the phones that keep it. On the phone, the PC's screen shows the folder; pick where it goes on the phone once (the
  system folder picker — no new permission) and the folder comes over with its sub-folders. From then on the phone asks
  the PC about once an hour, when it joins Wi-Fi and when the app opens, and takes only new and changed files; [지금
  받기] asks at once and the PC's [지금 알리기] tells the phones to look now. Nothing watches the folder on the PC: the
  signed-in user's tray reads it only when a phone asks, so someone must be signed in (DECISIONS M-82,
  docs/FOLDER_TO_PHONE.md).
- **Safe by default.** Files come only on Wi-Fi and over the same network or Tailscale (each can be turned off per
  folder). A file changed on the phone is never overwritten — the PC's new version goes beside it as "이름 (PC).ext";
  a file of the same name the phone already had is kept and the PC's comes as "이름 (2).ext". Files deleted on the PC
  stay on the phone unless "PC에서 지운 파일 지우기" is on, and then only files this feature wrote and nobody touched.
  Hidden and system files, junctions, Office lock files and files over 2 GB are left out.
- **When the phone joins Wi-Fi it looks once**, after the connection has held for 5 minutes and no sooner than 30
  minutes after the last look, so a Wi-Fi that keeps dropping doesn't make the PC read the folder again and again.
  Files cut off by a dropped connection go on from where they stopped. (Android's Wi-Fi callback fires once and is
  then dropped, so the app arms it only while the phone is off Wi-Fi and arms it again when it leaves.)
- **A file removed on the phone stays removed** until the PC's copy changes; it is not fetched again every hour.

### Protocol
- New routes `GET /api/v1/folder`, `GET /api/v1/folder/list`, `POST /api/v1/folder/pull`, all sealed with the
  clipboard key; a push of kind `folder`; the app lists `folder` in `features`. `GET /api/v1/transfer/offer` answers
  409 `preparing` while the PC is still preparing a folder's files. Older PCs answer 404 and the app shows nothing.

## v0.63.0 — Delete notifications one by one

### Added
- **Delete a notification on its own in the PC notification center.** Each notification another device sent has a
  × at the right of its row. The button at the bottom left follows the source picked on the left: "보낸 클립보드
  비우기", "ASUS-EXPERTBOOK 비우기" and so on empty just that source, "모두 지우기" under 전체 everything as before.
  This PC's alerts stay (their log also holds back repeated alerts) and go after 30 days (DECISIONS M-81).
- **Swipe a card away in the phone's notification center**, either way; a bundle goes whole. A bar at the bottom
  says what went, with [되돌리기] for a few seconds. With a kind or a PC picked, the bin icon empties just that list.
  Deleting used to be only in an opened card, where it was easy to miss.

### Changed
- **Tapping a Homebase notification on the phone opens it in the notification center**, unfolded with its full text
  (its bundle opened if it is in one), instead of the PC's screen. The card's "PC 열기" still leads there; an
  alert's "AI 조언" button still opens the PC and asks.

## v0.62.0 — Send the clipboard from the device list

### Added
- **Ctrl+V on the Homebase window's device list sends what is copied to the selected device.** Pick a phone or a
  linked PC and press Ctrl+V: copied text goes to its clipboard, a picture (a screenshot) and files copied in
  Explorer go as files, folders after asking to zip them — the same as the tray's "클립보드 보내기". With this PC (or
  a device seen only through another PC) selected, Ctrl+V asks where to send. Text a password manager copied is
  sent only after confirming, as before (DECISIONS M-80).
- **Right-clicking a phone or PC in the list offers "클립보드 보내기"**, greyed out while nothing is copied. The
  hint under the list says both ways.
- **Sends from the Homebase window say how they went in the window.** A Ctrl+V, a tile's "클립보드 보내기" or a drop
  raises a large message at the bottom of the window: blue while sending, green with the device's name (and the
  start of the text) once sent, amber with the reason when it wasn't. Files say they are on their way; the tray
  notification still tells when each device has them.

## v0.61.0 — Quick send from the share sheet

### Added
- **Send to a PC straight from its share-sheet shortcut.** Settings › Sharing › "PC 바로가기로 공유하면 바로 보내기"
  (off by default; `링크만` or `링크와 텍스트`) makes the PC shortcuts at the top of Android's share sheet send text
  without opening the share center. A toast confirms; a failure leaves a notification with [다시 보내기] and
  [다른 기기로]. At most 10 quick sends a minute; anything else still opens the share center. Sharing a Threads
  post this way puts its link on the PC clipboard, where a clipboard-watching downloader such as Threads Archiver
  picks it up (DECISIONS M-78, `docs/QUICK_SEND.md`).
- **The PC chooses what a quick send may put on its clipboard**: all text, only text with a link, or only links to
  listed sites (default, `threads.com` and `threads.net`); the last two put only the matching link, not the
  rest of the text. Anything outside that range leaves the clipboard alone
  and shows a Homebase toast with [클립보드에 복사]. Quick sends are placed at least one second apart so a
  clipboard watcher polling every half second sees each one. Text sent from the share center or the tray is placed
  as before.
- **The dashboard shows quick receiving**: its range, how many arrived today and when the last one did, and — when
  Threads is in range — whether Threads Archiver is running. A Threads link placed while Archiver is closed raises
  a toast saying so.

## v0.60.4 — Installed-model selection and in-app downloads

### Changed
- **Choose an installed model before asking for AI advice.** The picker only lists models Ollama has
  downloaded. An unavailable configured model is explained above the picker, instead of appearing as the
  selected installed model. Saving the choice applies it; advice is enabled when that model is ready.
- **Download a first model inside Homebase.** When no model is installed, enter its name and download with
  progress, cancellation, and errors shown in the app. A successful download refreshes the installed-model
  list automatically. The setup checklist also downloads its configured model without opening a command prompt.

## v0.60.3 — Qwen 3.5 PC advice

### Fixed
- **AI advice works with Qwen 3.5 and other models that enable thinking by default.** Homebase requests
  a direct answer (`think: false`) so internal reasoning cannot use up the short advice token budget and
  leave an empty reply. The existing timeout, reply limit, and model keep-alive still apply.

## v0.60.2 — Security hardening

### Security
- **Group introduction codes pair only the kind of device they were made for**: a PC code by default, so a
  linked PC can no longer pair itself as a phone with the code it fetches (`POST /api/v1/group/offer`) and gain
  phone privileges (`POST /api/v1/push`, `/api/v1/approval`, `/api/v1/commands`). A phone joining the group's
  other PCs still gets a phone code: the member it asks (`/api/v1/group/introduce`) requests one on its behalf
  (`{"kind":"phone"}`, honored only from a linked PC — DECISIONS M-77). Until the introducing PC runs this
  version too, a phone's automatic joining through it waits.
- **Paired PCs are bound to their `pcId`**, stopping one linked PC from spoofing another PC's `pcId` in
  `POST /api/v1/presence` to hijack its stored endpoints and exfiltrate bearer tokens.
- **Uninstall cleanup (`uninstall-service.ps1`, `ClaudeHookSetup.RemoveFrom`) rejects symlinks, directory
  junctions, and hardlinks** inside user profiles and updates `settings.json` in place on the verified handle,
  preventing elevated arbitrary-file overwrite/delete attacks.
- **SSRF protection on group links and UnifiedPush**: `HubLinkService` and `HubClient` validate all endpoints
  through `HubPaths.Usable` and disable HTTP redirects; UnifiedPush registration and outbound connections reject
  loopback, private, link-local, and CGNAT addresses (including after DNS resolution) and disable redirects.
- **Bounded `ChunkRanges.Parse`** on both PC and Android so malformed range headers cannot trigger unbounded
  memory allocation.
- **`homebase://` protocol handler hardening**: replaced the executable extension denylist in `ReceivedToast`
  with a strict safe-to-open allowlist (all other files reveal in Explorer instead of running via ShellExecute),
  and enforced exact argument arity for `--toast` before other CLI flags.
- **Per-PC HMAC-SHA256 authentication on UnifiedPush messages**: the PC signs outgoing push notifications with
  each device's token hash, and Android verifies the MAC whenever present and requires it for Claude Code
  approval prompts so another paired PC cannot spoof approvals.
- **Android endpoint validation and cleartext guard**: `Endpoint.parse` enforces per-transport host and TLS
  rules, and `HomebaseApi` disables redirects and blocks cleartext HTTP outside Tailscale (`100.64.0.0/10`,
  `*.ts.net`) and loopback.
- **Installer hardening**: `bootstrap.ps1` downloads into a SYSTEM/Administrators-only private folder and
  verifies `Homebase-Setup.zip.sha256` before extracting (in Windows PowerShell 5.1 and PowerShell 7 alike);
  Inno Setup launches `Homebase.Tray.exe` with `runasoriginaluser`.
- **Defense-in-depth**: bounded unauthenticated pairing concurrency and body timeout on `MobileApiServer`,
  added a 250 ms regex match timeout to `RegexTextMasker` — a text a masking pattern runs out of time on is
  withheld whole (`[masked]`) rather than forwarded unmasked — and invoked `netsh.exe` by full `System32` path
  in `MobileFirewall`.

## v0.60.1 — Phone: leftover ntfy subscriptions are let go

### Fixed
- Phone: **a reinstalled app no longer leaves its old subscription in ntfy** (or another UnifiedPush
  distributor). Uninstalling the app doesn't end its registration, and the new install doesn't know the old
  one, so each reinstall — or a switch between the GitHub and Play builds — added a subscription to ntfy's list,
  and a PC that still had the old connection kept pushing to it. The app now unregisters a registration that
  isn't its own as soon as the distributor delivers anything for it (DECISIONS M-76). One left before this
  version goes with the next notification a PC sends to the old connection, so remove the old connection on the
  PC (Settings › Phone › clean up old connections) after that, not before — or delete the subscription in ntfy
  by hand.
- Phone: choosing the distributor again while push is on lets the previous registration go instead of keeping
  it next to the new one.

## v0.60.0 — Hardening: old connections, clipboard, notification center, updates and logs

Clears the open hardening issues from v0.41.0 to v0.58.0 (#74 #77 #80 #88 #106 #109 #111 #113 #115 #117 #119
#121). What needs a real device, a product decision or a protocol change moved to #58.

### Fixed
- **A phone in use is no longer taken for an old connection** (marked in Settings › Phone, hidden from the device
  lists since v0.59.0) just because its last-seen time had not been saved yet. The PC saves that time every 10
  minutes; the check now uses the exact time of the phone's last request.
- **Long text another phone sent through the PC keeps the sender's name** when the phone fetches it with a tap,
  instead of showing only the PC's name in "받은 클립보드" (clipboard received).
- The notification center's "클립보드에 복사" (Copy to clipboard) link goes back to its label two seconds after you
  click it, instead of saying "복사했습니다" until the list was redrawn.
- **Saving settings replaces the configuration file in one step**, so the service never reads it while it is
  missing. Before, the old file was deleted and the new one moved in.
- **Updates install into the folder Homebase was installed in.** The update always copied into
  `C:\Program Files\Homebase`, so a PC installed elsewhere did not update. It now reads the folder from the
  service (DECISIONS M-75).
- Phone: a notification kind the app doesn't know yet (sent by a newer PC) stays quiet when the PC marks it
  informational, instead of popping up with sound and vibration (DECISIONS M-74).
- Phone (GitHub build): a background update download stops when Android stops the update job, instead of
  finishing its retries first. A stopped download is not counted as a failed attempt.
- Phone (Play build): the "새 버전" (new version) notification goes away once Play has installed the update,
  instead of staying until the app is opened.

### Changed
- Clicking a clipboard balloon ("클립보드를 보냈습니다", "클립보드에 넣었습니다") opens the notification center on
  "보낸 클립보드" or "받은 클립보드".
- A linked PC that answers but refuses this PC's status reports now says so in the device list, and that its
  notifications are not relayed until it accepts them — usually a version mismatch between the two PCs.
- Settings › Phone reads the phone list only when it changed, not every 5 seconds while it is open.
- The service no longer rewrites the data folder's permissions at every start when they are already right.
- Phone: **tapping a receive notification** (receiving, waiting, failed) opens the notification center on
  "받은 파일" (received files) at that transfer, like the send notifications since v0.55.0.
- Phone: the notification center scrolls to the entry a notification opened, and opens a transfer's entry when
  its record arrives if you tapped the notification while it was still under way. A notification tapped just
  before the screen rotates still opens its entry.
- Phone: the share center fits more device tiles per row on tablets and in landscape, asks for photo and video
  thumbnails at the size they are shown (sharper on high-density screens), and shows "+n" when more than five
  places are picked.
- Phone: the history keeps the newest 100 clipboard entries (other entries keep the 500-entry, 30-day limit), so
  the encrypted history file stays small (DECISIONS M-73).
- Phone: Settings shows how the last automatic install went (GitHub build: installed, Android asked to confirm,
  or why it failed) and why the last update check failed (Play build: for example, not installed from Play).
- Phone (Play build): coming back to the app checks for a new version when the 6-hour check is due, not only
  when the app starts.
- Phone: the notification priority screen also says that a changed default (for example urgent → quiet) resets
  what you changed for that kind in Android's settings.

### Diagnostics
- tray.log records how long preparing the Homebase window took, whether you clicked while it was being prepared,
  and how long the first click took to show it (a warning above 500 ms).
- The Agent log says which phones a forwarded notification was pushed to, or that every phone was skipped
  because it already has it.
- An unhandled tray error leaves at least one line in tray.log even when memory has run out.
- The update log names the folder it installs into.
- `docs/ELEVATED_CHECKS.md`: a manual checklist for releases that change the administrator steps (installing
  updates, saving settings, data folder permissions, setup).
- `docs/PLAY_RELEASE.md`: release to every Play test track in use (internal and closed), and how to build and
  check the AAB when memory is low.
- The Mobile CI check that the Play build carries no self-update code now looks only at manifest elements, so a
  comment that names them no longer fails it.

### Known limits
- Setup scripts run by hand (`install-service.ps1`, `register-startup-tray.ps1`, `enable-temperature.ps1`) still
  assume `C:\Program Files\Homebase`.
## v0.59.0 — Remote command keys that match the app, and old phone connections out of sight

### Changed
- **Phone app: the PC screen's remote commands look like the rest of the screen.** They were a card of outlined
  buttons with text symbols (the mute one came out as a colour emoji), which read as a separate design. They are now a
  "원격 명령" section like the other headings, with keys cut from the same faceplate as the app cards below and drawn
  glyphs in one weight for screen off, the media and volume keys and sleep. The key being sent gets an amber edge, the
  way the tabs mark the one chosen, and a restart counting down shows with the amber rail of the app in use. **AI 조언
  받기** above them is the same kind of key instead of an outlined button.

### Fixed
- **The old connection a reinstalled phone leaves behind no longer shows as another phone.** After reinstalling the
  Homebase app (or switching between the GitHub and Play versions) and connecting again, the old entry showed in the
  phone's 다른 기기 list and as a place to send to ("다른 휴대폰 · PC 경유", the PC's 보내기). Entries that v0.58.0 marks
  as such are now left out of those lists and the Homebase window's Devices tab; one that reports again shows again.
  They are still removed only when you confirm: the Devices tab now says how many are hidden, with **정리…** taking you
  to Settings › Phone, where **예전 연결 정리** removes them.

## v0.58.0 — Clean up the old connection of a phone you connected again

### Added
- **Settings › Phone marks the old connection a reinstalled phone leaves behind, and cleans it up in one step.**
  Reinstalling the Homebase app, or switching between the GitHub and Play versions, and connecting again adds the
  phone anew, so the old entry stayed listed and showed on the phone as another phone ("다른 휴대폰 · PC 경유" in the
  share center, 다른 기기). When a phone with the same name and model connects again and the older entry has been
  quiet since, that entry says "다시 연결하기 전의 예전 연결로 보입니다", and **예전 연결 정리** above the list takes such
  entries out of the whole group after you confirm. The phone you connected again stays. It appears right after you
  scan the QR code. Nothing is removed by itself: a second phone with the same name that has been off looks the
  same, so the confirmation lists each entry with when it was last heard from.

### Fixed
- **The Devices tab shows the phone you use, not its old connection.** Phones with the same name are shown once; the
  one paired first used to win, so after connecting again the tab showed the old, offline entry. It now shows the
  one that is online or was heard from last.

## v0.57.1 — The Play build no longer asks for a portrait screen

### Fixed
- **Google Play no longer lists "portrait screen" as something your device must have.** The QR scanner is locked to
  portrait, and Play read that as a required hardware feature, so every Play release was flagged as limiting which
  devices can install the app. The app now says portrait is optional. The scanner still opens in portrait, and the
  devices that can install the app are the same.

## v0.57.0 — Clipboard history on both ends

### Added
- **The text you send between devices is kept, on both ends.** A PC sending text to the phone showed "받은 텍스트를
  복사했습니다", and tapping it did nothing. Now the tap opens the app's notification center on **받은 클립보드** with that
  text open: read it whole, **복사** to put it back on the clipboard, or **삭제**. Text the phone sends (share menu,
  quick settings tile, a PC card's menu) is kept as **보낸 클립보드**, with where it went and how it went. Long text a
  tap fetched is kept once it is fetched.
- **The PC's notification center has a 클립보드 section** — **받은 클립보드** (text a phone or another PC put on this
  clipboard) and **보낸 클립보드** (one entry per device the tray sent to, with "보냄" or why it failed). Click an entry to
  read the whole text, **클립보드에 복사** to copy it again.
- Entries keep the text's first 2,000 characters (the title says so when it was longer). Text a password manager
  marked sensitive keeps only its length. Like other entries, they go after 30 days and can be deleted. The privacy
  policy says so.

## v0.56.2 — The Homebase window opens the moment you click the tray icon

### Fixed
- **The first click on the tray icon no longer waits 1–3 seconds for the Homebase window.** The window was built
  on that first click, and its first show did one-time work — creating the window, applying every page's
  templates, the first layout and paint, compiling all that code — while you waited: measured 1.5–3.4 s from the
  click, and still 0.5–1 s with the window already built. The tray now does that work once, a few seconds after it
  starts, off screen and without taking the focus or a taskbar button, then hides the window again. The first click
  now shows it in about 0.1–0.35 s, like every click after it. A click while it is being prepared (under a second)
  waits for that and then shows the window where it belongs.

## v0.56.1 — Your phone's notifications don't come back to it

### Fixed
- **A PC that just started no longer pushes a phone's own notification back to that phone.** With two PCs linked
  to each other and the phone connected to both, a notification the phone sent while one PC was restarting reached
  that PC a moment later through the other PC's inbox. The PC relayed it before it had heard which phones the
  other PC already pushes to, so it skipped nobody and the phone got its own notification again, labelled
  "Galaxy S24 · 카카오톡". A linked PC now waits for the other PC's first reply about its phones before it relays
  anything from it. Steady-state relaying was already right; this was the first few seconds after an Agent start.

## v0.56.0 — A share center that looks the part

### Changed
- **The phone's share center is redrawn.** Choosing Homebase in another app's share menu opened a plain checklist
  and two buttons. Now what you send sits large on a dark panel under the title: the summary ("사진 4장 · 140KB"),
  one picture across the width or several as a strip of bigger thumbnails, or the text set off by an amber rule,
  with **+ 사진·동영상** and **+ 파일** and how many of the 20 are used. PCs and phones are tiles, two to a row,
  each with its badge, a PC or phone mark, its name and a status light; a picked tile gets an amber frame and a
  check. At the bottom, the picked devices' badges and names and **공유 시작 · 2곳**. The separate 취소 button is
  gone: ← at the top and the system back still cancel. What is sent, and when, is unchanged.

## v0.55.0 — Tapping a file-sending notification shows what you sent

### Changed
- **Tapping a file-sending notification opens the sent files.** The phone's "보내는 중", "보냈습니다",
  "보내지 못했습니다" and "기다리는 중" notifications did nothing when tapped. They now open the app's
  notification center on **보낸 파일**, with that transfer's entry already open (to whom, the file names, how it went).
  While it is still being sent there is no entry for it yet, so you see the files sent before; it appears when the
  transfer ends. Cancel still works as before.

## v0.54.2 — A balloon when Windows blocks Homebase's notifications

### Fixed
- **Received files fall back to a balloon when Windows blocks Homebase's notifications.** With Homebase turned off
  in Settings › System › Notifications (or notifications off for the Windows user, or a policy against them),
  the "files received" toast and the restart countdown went nowhere: Windows drops such a toast without a word, so
  the PC showed nothing and tray.log said nothing, while the notification center still listed the file. The tray
  now checks first and shows a tray balloon instead, as before v0.53.0, and tray.log says once why the toast was
  blocked. Do not disturb is unchanged: the toast still goes quietly to the notification center.

## v0.54.1 — The tray comes back after a crash

### Fixed
- **The tray comes back after a crash.** A tray that crashed or stopped responding stayed gone until the next
  sign-in, and with it the phone's live view, file sharing, remote commands and notification forwarding. Windows
  now starts it again a few seconds later (once it had run for a minute, so a tray failing at start does not
  loop), and tray.log says so. Quitting from the menu and updates do not restart it. Where Windows Error Reporting
  is turned off by policy, the tray still waits for the next sign-in. The crash that showed this
  was Windows running out of virtual memory (emulators, build daemons and many apps at once): any process can
  fail then, and the tray was one of them.

## v0.54.0 — Remote commands: lock, media, restart and more from the phone

### Added
- **Remote commands.** A PC's screen in the app has a **원격 명령** card: lock, screen off, media (play/pause,
  next, previous), volume (mute, up, down), restart and sleep — whatever that PC allows. Restart shows a 60-second
  countdown on the PC with **Cancel** (in a Windows notification and the tray menu), and the phone has **취소** too;
  the phone that asked hears when the PC is back.
- **Allowed per PC.** Settings › Phone › **원격 명령**: lock and screen off, media and volume are on; restart and sleep
  are off until turned on (APPLY, administrator approval).
- **Custom commands.** Register programs on the PC (name, program, fixed arguments) for phones to run, like KDE
  Connect's "Run command". They run with your own rights; the phone can only pick one.
- **Wake-on-LAN.** The app remembers each PC's network adapters and offers **깨우기** when the PC is asleep or off
  (same Wi-Fi; Wake-on-LAN must be on in the PC's BIOS).
- Every command is kept in the PC's notification center (**원격 명령**) and the app's (**보낸 명령**).

### Security
- Phones only (not other PCs). Each request is sealed with the key the phone agreed with that PC, carries a fresh id
  and the time, and runs at most once; at most ten a minute. Restart, sleep and custom commands ask the phone's
  owner to unlock the phone first. There is still no way to run arbitrary commands.

## v0.53.0 — Quick share: the share center, several devices at once, phone to phone

### Added
- **Homebase share center.** Share photos, files or text to **Homebase** from any app and a share screen opens:
  previews of what you picked (add more with **+ 더 고르기**), every connected PC and the other phones with
  checkboxes — tick several — and **공유 시작**. The devices you sent to last are ticked already.
- **Phone to phone.** Other phones paired with your PC are listed as "… · 집 PC 경유": the PC passes the photos,
  files or text on, and the other phone gets them like files from a PC, with your phone's name on the notification.
- **Phones fetch files at once.** Files a PC sends now start downloading on the phone as soon as the notification
  comes, whatever their size. On mobile data, over 25 MB still asks first, unless **모바일 데이터에서도 자동으로
  받기** is turned on in the app's settings.
- **File history on the phone.** The app's notification center keeps what was received and sent (names, size,
  device — not the files), with filters for **받은 파일** and **보낸 파일**.
- **PCs in the share sheet.** On Android 10 and later the share sheet's top row shows your PCs; picking one opens
  the share center with that PC ticked.
- Upload and download notifications say when the Cloudflare path is in use (it can be slow).
- **Received files pop up above the clock on the PC.** A Windows notification replaces the tray balloon: a single
  photo shows in it, with **열기** and **폴더 열기**. With Do not disturb on, it goes quietly to the notification
  center, and its buttons still work from there.

### Security
- Passing on from phone to phone: your PC opens what the sending phone sealed with its own key and seals it again
  with the receiving phone's key. The PC keeps files only until the other phone has them (at most a day), in its
  service-only folder. A phone can pass things only to phones paired with the same PC.

### Notes
- Phone to phone needs this version on the PC and on both phones; an older PC simply lists no phones.

## v0.52.0 — Send from Explorer, drop files on Homebase, file history

### Added
- **Send to › Homebase in Explorer.** Right-click files or a folder, **Send to › Homebase** (on Windows 11 under
  **Show more options**), tick the phones and PCs in the small window that opens, and press **보내기**. The devices
  of the last send are ticked already. It works with Homebase closed too: it starts and then asks. The menu entry
  is a shortcut the tray keeps for each Windows user; **Settings › Phone › Send to menu** turns it off.
- **Drop files on the Homebase window.** Drag files, folders or selected text onto a phone or PC in the device
  list to send them there; drop them anywhere else on the page to pick the devices. Text goes as clipboard text.
- **Folders, and more than 20 files, go as one zip.** Homebase asks first, zips them in your temp folder with your
  own rights (hidden and system files left out), sends the zip and deletes it.
- **File history in the notification center.** Files sent from this PC are kept beside the ones received, with
  the device and how it ended (sent, received, or why not). Two new filters, **받은 파일** and **보낸 파일**, show
  only those, and a received file's entry has **폴더 열기**.
- `mobile.filesStoreGiB` (default 10) sets how much this PC keeps at once for files on the way, each direction.

### Fixed
- A file-send test could fail now and then on a fast machine: a finished send now deletes its folder before the
  last progress goes out (#101).

## v0.51.0 — Send files from the PC to phones and other PCs

### Added
- **Send files from the PC.** The tray menu has **Send files to ▸**: pick a phone or a PC of your group (or all
  of them), then the files. A phone gets a notification — small sends (up to 25 MB on Wi-Fi) are saved at
  once, bigger ones with a tap on **받기** — and photos and videos land in the gallery (Pictures/Homebase),
  everything else in Download/Homebase. Another PC saves them in its Downloads\Homebase, like files from a
  phone.
- **Send clipboard to ▸** now sends what you copied, whatever it is: files copied in Explorer go as files, a
  screenshot or a copied picture as a PNG, text as before.
- A balloon says how each device fared, and another one when a phone has fetched the files. Files wait on
  this PC for a day for a phone that is off.

### Security
- Files are sealed for each phone with the key it agreed with this PC (v0.49.0), chunk by chunk, and checked
  against their hashes before they are saved. The monitoring service keeps its copy in its own folder; the tray
  reads your files with your own rights.

### Notes
- Phones need the v0.51.0 app to be offered (older ones can't fetch files); another PC needs v0.50.0 or later.

## v0.50.0 — Send photos and files from the phone to the PC

### Added
- **Share photos and files to a PC.** Pick **Homebase** in any app's share menu (one file or many, any kind),
  choose the PC, and they land in that PC's **Downloads\Homebase** folder. A PC card's menu has
  **파일 보내기** for the system file picker, and the quick settings tile **클립보드 → PC** sends a copied
  picture too. A single photo also goes onto the PC's clipboard, ready to paste. Clicking the balloon
  shows the files in Explorer, and the PC's notification center lists what arrived (names and sizes only).
- **Big files keep going.** Files go up in 4 MB pieces in the background — on Android 14 and later as a
  user-started transfer with a progress notification — and pick up where they stopped when the network
  drops or switches. Up to 20 files, 2 GB each, 4 GB at once. On mobile data, sending more than 20 MB asks
  first.
- If nobody is signed in to the PC, the files wait there for a day and are saved at the next sign-in.

### Security
- Files are encrypted end to end with a key made for each transfer from the key the phone and PC agreed
  (v0.49.0), on every path including Cloudflare. File names are encrypted too. Each file is checked against
  its hash before it is saved, and a file that changed on the way is dropped.
- The monitoring service (which runs as SYSTEM) never writes into your folders: it keeps the files in its
  own folder, and the tray saves them with your own rights. Saved files are marked as downloaded from the
  internet, so Windows warns before running or opening them, and nothing is opened automatically. File
  names are cleaned (no paths, reserved names, hidden direction marks that fake an extension).
- Every request body to the PC now has a time limit, so a slow sender can no longer hold a connection open.

### Notes
- Sending from the PC to a phone or another PC comes next (`docs/FILE_SHARE.md`, 2b).
- Both ends need v0.50.0: an older PC answers "update Homebase there first".

## v0.49.0 — Send clipboard text between your PCs and phones

### Added
- **Send the clipboard from the PC.** The tray menu has **Send clipboard to ▸** with the phones and PCs of
  your group: it sends the text on this PC's clipboard to the one you pick, or to all of them. A phone gets
  it on its clipboard at once, with a quiet notification; another PC gets it on its clipboard with a balloon
  ("paste it with Ctrl+V"). Text too long for one push (about a thousand Korean characters) arrives as a
  notification to tap, and stays on the PC for ten minutes.
- **Send the clipboard from the phone.** Share text to **Homebase** from any app, use the new quick
  settings tile **클립보드 → PC**, or **클립보드 보내기** on a PC's card: the text lands on that PC's
  clipboard. The PC it went to last is remembered.
- **Passwords are handled with care.** When a password manager put the text on the clipboard, the tray
  asks before sending it, and the device that receives it keeps it out of clipboard history (Win+V, cloud
  sync) and out of notification previews.
- Clipboard text is encrypted end to end with a key that device and that PC agree once (ECDH, only public
  keys travel), on every path — including Cloudflare, whose edge would otherwise see it. It is never logged
  or stored; logs keep only the length and the device.
- The sender hears whether the text really reached the clipboard: a PC whose clipboard stayed busy says so,
  and the same text can simply be sent again.

### Notes
- This is sending by hand, not syncing: nothing watches the clipboard. Android does not let apps read the
  clipboard in the background, and the push quota would not last. Images and files come next
  (`docs/CLIPBOARD_SHARE.md`).
- Both ends need v0.49.0: an older phone app is not offered as a target, and an older PC answers
  "update Homebase there first".

## v0.48.0 — AI advice, step two: turn it on by itself, ask from an alert, keep it

### Added
- **Settings › AI advice › AI on its own.** Two switches for what the PC does with its local AI by itself,
  both off at first: **send advice when the PC stays overloaded** — CPU, memory, a disk or a temperature
  over its threshold for about ten minutes (the thresholds are shown) — and **explain event-log errors**,
  a short note on what an error means and what to check. APPLY saves both with one administrator approval
  and the monitoring service restarts. Until now both meant editing the config file.
- **Phone: an "AI 조언" button on alerts.** A push about a process, service, website or port that stopped,
  or an event-log error, has an **AI 조언** button: it opens that PC and asks its AI at once.
- **Advice is kept in the notification center**, on the PC as one of this PC's own entries (app "AI 조언")
  and on the phone under PC state advice (center only, no notification), so it can be read again later.
  The same advice handed out again within a minute is kept once.

### Changed
- Phone: the advice on a PC's screen stays when the phone is turned, and a request still waiting can be
  stopped (그만 기다리기) instead of locking the card.
- Clearing relayed notifications in the tray's notification center also clears the advice kept there.

## v0.47.0 — Pick the AI advice model from a list

### Changed
- **Settings › AI advice picks the model from a list instead of a text field.** The list holds the models
  Ollama has pulled on this PC (as of the last check), by name, with the one in use marked; SAVE is offered
  only once a different one is picked. A configured model that isn't pulled yet is still listed first,
  marked as such, so the list never hides what is set. With Ollama not running or no model pulled the list
  is greyed out and says what to do. To add a model, pull it (`ollama pull <name>`) and press Re-check —
  typing a name that isn't on the PC is gone, and with it saving a model that would fail at the next
  advice. A pick that isn't saved yet survives a re-check while the server still has it.
- Homebase's windows have a themed drop-down list (the text field's look, with a chevron), used here first.

## v0.46.0 — Ask the PC's AI for advice from the app

### Added
- **AI advice from the phone app.** A PC's screen in the Homebase app has an **AI 조언 받기** (Get AI advice)
  button under the gauges: the PC's local AI (Ollama) looks at its current readings — CPU, memory, disks,
  temperature, recent alerts — and says what to check. The advice shows with the readings it was based on,
  the model and the time. Until now this was only Telegram's `/advise`.
- **…and from the tray.** Settings › AI advice has **Get advice now**, the same advice on the PC.
- When there is no advice, both say why in plain words and what to do on the PC: start Ollama, pull the
  model, or wait and try again. In the tray, the Ollama row above then offers the matching button.
- Advice is written once at a time and handed out again for a minute, so two phones asking together, or
  asking twice, don't keep the PC's GPU busy. The model's text is always shown as plain text.
- PC: `POST /api/v1/advise` for paired devices (DECISIONS M-60). A PC on v0.45.0 or older doesn't have it;
  the app then asks you to update the PC.

## v0.45.0 — A linked PC that moved is reached again; Refresh on the Devices page

### Fixed
- **A PC could stay "connecting…" for good on one side of a two-way link.** Each PC keeps the paths of the
  PCs it links to and re-reads them every 10 minutes, but only from that PC itself. When the other PC's
  Tailscale happened to be down at one of those reads, its Tailscale paths were dropped from the copy; once
  its Quick Tunnel then restarted under a new name (Cloudflare HTTP 530) and its LAN address was out of
  reach, nothing was left — and no way to learn the new paths either, short of linking again by hand. The
  other direction kept working, so one PC saw the other and not the reverse.
  - A linked PC now names its current paths in the status report it sends every 30 seconds. A PC whose own
    link back to it can't get through takes the usable ones (private LAN with its certificate pin, tailnet
    addresses and `*.ts.net` names, Cloudflare host names; never loopback) and tries them at once. A link
    that works is left alone.
  - Re-reading a PC's paths keeps its Tailscale paths when the new list has none: tailnet addresses don't
    change, so a list read while its Tailscale was briefly down no longer loses them.
  - Cloudflare answering that the tunnel behind a name is gone (502, 504, 520–530) now moves on to the next
    path instead of counting as the PC's answer.
  - Both PCs need v0.45.0 for the first point. A link that already lost its Tailscale path comes back by
    itself once the other PC is updated too.

### Added
- **Refresh on the Devices page** — the button next to "+ Connect a phone or PC", or F5. Like pulling the
  phone app's list down: the service tries every linked PC now instead of at its next turn (up to 30 s, or
  5 minutes after a refusal), syncs the group at once (including PCs it gave up on for 10 minutes), waits up
  to 8 seconds for the answers and reads the list again. The icon turns while it runs. An older service just
  re-reads the list.

## v0.44.0 — AI advice (Ollama) in Settings: set it up and change the model

### Fixed
- **Local AI (Ollama) setup is reachable after the setup checklist is closed.** Checking Ollama, starting
  it (which also makes it run at sign-in) and pulling the model were only in the first-run checklist;
  Settings had no place for them, so once the checklist was closed there was no way back short of the tray
  menu's "Setup checklist". Settings now has an **AI advice** area with the same row — state, Get Ollama /
  Start Ollama / Run pull — plus the model and server the Agent is configured to use, and a re-check
  button for after a pull finishes. It is checked again each time the area is opened.

### Added
- **Change the AI advice model in Settings › AI advice.** Type a model name, or click one of the models
  already pulled on this PC, and save: it asks for administrator approval once, writes `llmAdvisor.model`
  (nothing else in the config changes) and restarts the monitoring service. If the new model isn't pulled
  yet, Run pull appears right above. Names are limited to the characters Ollama uses, so nothing else can
  reach the pull command or the config.

## v0.43.1 — Install without Telegram; the setup checklist puts the phone first

### Fixed
- **The one-line install (`irm …/bootstrap.ps1 | iex`) and `setup.ps1` from `Homebase-Setup.zip` no longer
  require Telegram.** They asked for a Telegram bot token and chat ID and stopped with "Telegram bot token is
  required." when left empty, although alerts go to the Homebase phone app (end-to-end encrypted push) and
  Telegram has been only the fallback since v0.16. Pressing Enter at the token (or chat ID) prompt now skips
  Telegram and the install carries on; it can be added later from the tray (Settings › Telegram). Run with
  `-NoInteractive`, setup no longer prompts at all and sets up Telegram only when `-Token` (or the token
  already on the PC) and `-ChatId` are given. `Homebase-Setup.exe` already installed without Telegram.
- The end of setup now says what to do next — start the tray, connect your phone (Settings › Phone, scan the
  QR code), and Telegram only as an option — instead of "send /ping on Telegram". The service description
  no longer calls Homebase "a bot for Telegram".

### Changed
- **The first-run setup checklist lists the phone as required and Telegram as optional.** REQUIRED now holds
  the monitoring service and the phone connection: whether it is turned on, reaches the service and has a
  paired phone, with a button to Settings › Phone and, once a phone is paired, a test alert. Telegram moved
  to OPTIONAL as "Telegram (fallback)"; not set up, it shows a grey "optional" chip instead of "set up".
- The About line in Settings describes Homebase as phone-first ("휴대폰으로 보는 개인 Windows PC
  모니터링"), with Telegram optional. The release download guide no longer says the setup wizard asks for
  Telegram.

## v0.43.0 — Only urgent phone notifications ring and vibrate

### Changed
- Phone: **by default, only notifications that need you now pop up with sound and vibration** — watch alerts
  (process, service, website/HTTP, port) and AI session permission prompts and input waits. Everything else —
  Windows app notifications, other devices' notifications, an AI session that finished, event log, PC advisor,
  boot — now arrives silently in the notification shade (no sound, no vibration, still bundled). Kinds and apps
  you set yourself in Settings → 알림 → 알림 우선순위 keep your choice; to have an app ring again, set that app
  to 보통 (sound and vibration) or 긴급 there. The notification center keeps everything as before.

## v0.42.3 — A linked PC shows once, and its live view opens whichever way gets through

### Fixed
- PC: **a linked PC no longer shows up among your phones.** In a group PCs connect both ways (each
  pairs with the other), so Settings › Phone listed the other PC under "연결된 휴대폰" (Paired phones)
  and again under "다른 PC 연결" (Link another PC). Paired phones now lists phones only, and each linked
  PC is one row under "다른 PC 연결": online when either direction is, with the state of the side that
  is reporting. Its "연결 끊기" (Unlink) takes it out of the group both ways.
- PC: **the Homebase window's device list shows such a PC once, and its live view opens even when this
  PC's own connection to it doesn't get through** (another network, a Quick Tunnel that restarted). It
  used to wait on "연결하는 중…" (connecting…) forever; it now shows the view that PC shares here, and
  switches back to the direct connection when that comes up, keeping your selection and the traces under
  the gauges. Its line reads "서로 연결됨" (linked both ways).

## v0.42.2 — The tray closes cleanly, and a click while it closes no longer shows a ".NET" error

### Fixed
- **Clicking the tray icon right after starting an update no longer shows a ".NET" error dialog.** With
  notification forwarding on, the tray never finished closing: it waited for the notification poller on the
  very thread that poller needed to stop, so it hung with its icon still showing until the update installer
  killed it. A click on that icon meanwhile tried to reopen the Homebase window the shutdown had already
  closed, and WinForms answered with its own error dialog (Continue / Quit). The tray now takes its icon down
  first, no longer waits for the poller, and ignores clicks once it is closing.
- The same hang affected **종료 (Exit)** in the tray menu and **"지금 다시 시작" (Restart now)** after turning
  notification forwarding off: the old tray stayed, frozen, and the restarted one quit at once because the old
  one was still there. Both now close the tray as they should.

### Diagnostics
- An error that nothing handled is now written to tray.log. One from a tray icon or menu click is logged and
  the tray keeps running, instead of showing WinForms' error dialog.

## v0.42.1 — Security fixes from an audit

### Security
- PC: **an update is installed only after it was verified, and only what was verified.** A release
  without its published SHA-256 (`Homebase-Setup.zip.sha256`) used to install unchecked; it is now
  refused. And the administrator step no longer runs a script from, or extracts the package in, your
  user `%TEMP%` (which any program running as you can change between the check and the install): the
  script is passed inline, the package is copied into a folder only SYSTEM and Administrators can open,
  its SHA-256 is checked again there, and it is extracted there. Windows PowerShell is started by its
  full path.
- PC: **saving settings applies exactly what Homebase wrote.** The settings were staged in `%TEMP%` and
  copied by an administrator script that was also kept there, so a program running as you could change
  either in the meantime — for instance to make the service (SYSTEM) start a program of its choosing as
  cloudflared. The administrator step now checks the staged settings' SHA-256, writes those bytes as a
  new file, and runs from its command line. Telegram setup also starts Windows PowerShell by full path.
- PC: **standard users can no longer create files in `C:\ProgramData\Homebase`**, where the service reads
  its settings (only read; the tray still writes its own log in `logs\`). The service applies this when it
  starts and removes links planted there; the installer applies it too, moves aside a settings file that
  no administrator created, and limits an install folder chosen outside Program Files to
  administrators (users read and run).
- PC: **a linked PC can no longer answer Claude Code approvals or register for push notifications** on
  another PC. Only phones did either; a PC's token doing it could have received approval prompts and
  answered "Allow" for you.
- PC: **linking refuses a PC that answers with another PC's id.** Before, an address handed over in a
  group introduction could pose as an already linked PC and have its real link dropped.

## v0.42.0 — The Play build tells you when a new version is out

### Added
- Phone (Google Play build): **a new version on Google Play is announced.** The app asks Google Play whether
  a newer version is out for you (twice a day, when you open the app after six hours, and when you pull the
  PC list down). When one is, a banner above the PC list and a notification (once per version) say
  "새 버전 X이 있습니다" (Version X is available); tapping either opens Homebase's page in the Play Store,
  which installs it. Turn it off in 설정 → 업데이트 → "새 버전 알림" (New version notifications)
  (DECISIONS M-57). The Play build still downloads and installs nothing itself.

### Known limits
- Google Play can report a new version a few hours after it is published, and if the Play Store has already
  updated the app on its own, the notification may arrive after the fact (it clears the next time the app
  opens). A copy not installed from Google Play (for example a sideloaded test build) only says that it can
  check for updates when installed from the Play Store.

## v0.41.0 — The phone app updates itself while you're not using it

### Added
- Phone (GitHub build): **new versions install themselves while the app is out of sight.** When the daily
  check finds a new version and no Homebase screen is open, the app downloads it, checks its SHA-256, and
  installs it without asking (Android 12+); a quiet notification then says "Homebase X(으)로
  업데이트했습니다" (Updated to X). Turn it off in 설정 → "새 버전 자동 설치" (Install new versions
  automatically) to keep the previous behavior: a notification, and installing when you tap (DECISIONS M-56).
  Updates you start from the open app still go through Android's install screen, as before.

### Known limits
- **Confirm once more.** Installing this version, and — if you installed the app from a browser or file
  manager — the first update after it, still ask for confirmation; after that, updates are silent. When
  Android asks, the app does not pop up an install screen on its own: you get the usual "new version"
  notification instead.
- Android 11 and older always ask; the app keeps notifying there. The Play build is updated by Google Play
  and has none of this.

## v0.40.0 — Hardening: updates, AI-session alerts, approvals and the phone's notification stack

### Fixed
- **An install that started on its own while you were away no longer leaves a notice that blocks updates.**
  When the startup countdown's install was not approved at the administrator prompt or failed, a notice
  waited for someone to close it, and until then the daily check and "업데이트 확인" (Check for updates) only
  answered that an update was already in progress. The notice is no longer shown for these installs; the next
  update window says where the install stopped, as before (DECISIONS M-55). Notices for installs you start
  yourself are unchanged.
- Homebase notices now open over the window that asked (the Homebase window, the update window) and stay
  above it, instead of possibly behind it when the tray had lost the foreground.
- **Claude Code permission prompts no longer wait 10 minutes when no phone takes them.** If every phone has
  "AI 세션 권한 요청" (AI session permission requests) turned off, the prompt is asked on the PC at once
  (DECISIONS M-54).
- A permission prompt whose tray disconnected (closed or restarted) is withdrawn from the phones right away
  instead of at its 10-minute deadline.
- **Uninstalling Homebase removes its Claude Code hook** from each user's `.claude\settings.json`, leaving
  the rest of the file (the previous file is kept as `settings.json.homebase.bak`).
- Phone: **the Homebase stack's summary stays true after you clear notifications.** Its "새 알림 N건"
  (N new notifications) count and lines are rewritten from what is left when one is swiped away or opened.
- Phone: when the stack's limits (8 per source, 24 in all) take older notifications out of the shade, the
  summary now says so — "이전 알림 N건은 알림 센터에 있습니다" (N earlier notifications are in the notification
  center).
- Phone: bundles left in the shade by v0.38 and earlier move into the single Homebase stack when the app
  opens.
- Phone: a notification relayed from another device no longer repeats the app's name in its title
  ("카카오톡: 김철수" → "김철수"); the line above already names the device and the app.

### Changed
- **An AI session found already waiting when the tray starts is announced once** if it started waiting in
  the last 10 minutes — for example while an update restarted the tray. Older waits are not replayed
  (DECISIONS M-53).
- New Codex sessions appear in the phone's work tab and alerts within a few seconds instead of up to
  30 seconds later.
- Phone: a relayed device's badge colour no longer matches one of your paired PCs' colours (unless all eight
  are taken), and the notification center keeps the colour each notification had when it arrived — also for
  PCs removed since.

### Diagnostics
- tray.log notes, once, when Claude Code or Codex session files stop having the fields Homebase reads (after
  an update of those tools changed their format), and when an update result notice was shown and closed.
- Phone: notification badges are drawn once per PC instead of for every notification.
- The tray now has automated tests (update flow windows), run in CI and before every release.

### Known limits
- Android 16 still gathers stand-alone Homebase notifications (permission prompts, kinds set to "하나씩")
  under one more "Homebase" entry of its own; giving each its own group does not change that (checked on the
  emulator), so it is left to Android.

## v0.39.1 — The update window no longer gets stuck at 100%

### Fixed
- **The update window no longer stays stuck on "설치하는 중… 관리자 승인 창에서 허용하세요" (Installing… approve the
  administrator prompt) at 100%.** When the administrator prompt was declined or closed unanswered, or the
  download or installer launch failed, the result notice opened *behind* the progress window and locked it:
  the window stayed at 100% with its Cancel and X buttons dead, and the notice that would have closed it could
  not be seen. The progress window now closes first, and the notice ("업데이트 취소" and the like) appears in its
  place.
- Homebase notices (update results and other confirmations) now have their own taskbar button, so one that opens
  behind another window can still be found and answered.

## v0.39.0 — Phone notifications stack under one Homebase entry

### Changed
- **One Homebase stack in the phone's notification shade.** Bundled notifications from every PC, app and
  relayed device now join a single Android group, so the shade shows one "Homebase" entry instead of one
  per PC and app (plus the loose ones Android folded on its own). Its header names who sent them
  ("작업실, 거실 외 1"), expanding it shows each notification with its PC badge and "PC · app" line, and
  tapping the summary opens the notification center. Each source still keeps its newest 8 in the shade,
  and the stack its newest 24 in all; everything stays in the notification center (DECISIONS M-52).
- The stack sits in the alerting section while it holds an alerting notification and moves to the silent
  section once those are dismissed, whatever order quiet and urgent notifications arrived in.

### Unchanged
- Claude Code permission prompts (허용/거부), kinds or apps set to "하나씩" (bundling off), and the tray's
  test notification still appear on their own. Android notification channels per PC and app, and the
  notification center's per-source stacks, are as before.

### Known limits
- Bundles left in the shade from the previous version stay until they are opened or cleared.
- When several stand-alone notifications pile up, Android may fold them into a second Homebase entry.

## v0.38.1 — The Notifications tab keeps its width

### Fixed
- The unread count on the Homebase window's **알림 센터 (Notifications)** tab is now a small amber badge on the
  tab's top-right corner, like the phone app's bell, instead of part of the label ("알림 센터 · 3"). Opening the
  tab (which marks everything read) no longer shortens it and moves the **설정 (Settings)** tab sideways. Screen
  readers still hear the count ("알림 센터, 새 알림 3건").

## v0.38.0 — Device aliases for the whole group

### Added
- **Name your devices on the PC.** On the tray dashboard, click the pencil next to a device's name (or
  press F2, or right-click its tile in the list) and type an alias — "작업실 PC", "내 폰". The alias
  replaces the name the device reports (such as `DESKTOP-5BP128L` or the phone's Android name) everywhere
  the tray shows it: the device list and header, "via …" lines, the notification center (senders and
  filters, past notifications included), the balloons of relayed notifications, and Settings › Phone.
  The reported name stays visible in small print. Leave the field empty, or choose "원래 이름"
  (Original name), to go back (DECISIONS M-50).
- **Aliases are shared across the device group.** An alias set on any phone or PC of the group shows on
  every member: a PC named on the phone shows under that name on the other phones and in every PC's tray,
  and a phone or PC named in one tray shows under it in the others and (for PCs) on the phones. The name
  set last wins. Other PCs get it at once (a PC that was off, within 2 minutes of coming back); phones when
  their PC list refreshes (pull to refresh, or within 10 minutes while the app is open). Aliases already
  set on a phone are shared the first time it syncs, and any alias set since wins over them
  (DECISIONS M-51).

### Changed
- The phone app's alias dialog now says the name is shown on every phone and PC of the group.

### Known limits
- Phones and PCs on v0.37.0 or older neither send nor receive aliases.
- A phone that renames itself (its Android device name) loses its alias until it is named again; a PC
  renamed in Windows keeps its alias.
- The phone app shows aliases of PCs only; phone aliases show in PC trays.
- Balloons show the alias only when the Agent is v0.38.0 or later.

## v0.37.0 — Notifications and Settings are tabs of the Homebase window

### Changed
- **One window instead of three.** The tray window now has three tabs in its header — **기기 (Devices)**,
  **알림 센터 (Notifications)** and **설정 (Settings)** — instead of opening the notification center and Settings
  as windows of their own (DECISIONS M-49). The tray menu's "알림 센터" and "설정…", a notification balloon and the
  setup checklist's Telegram button open the same window on that tab. The unread count sits on the Notifications tab.
  - Every tab has a list down the left like the device list. Settings lists its areas — Phone, Telegram, Notification
    forwarding, Watch list, Updates — each with a line on what it holds. The notification center lists its sources —
    everything, this PC's alerts and each device that sent something, with how many — and "모두 지우기" sits under them.
  - The chips on this PC's page (notification forwarding, phone connection, Telegram) open the Settings area they
    belong to instead of always the Phone area.
  - Switching tabs keeps what you typed in Settings; hiding the window drops unsaved input, the bot token included,
    as closing the Settings window did. A pairing QR that ran out while you were elsewhere is replaced when the Phone
    area comes back into view.
  - Nothing is read for a tab until it is in view, and the device page stops asking for live views while another tab
    is in front.
- English UI: the Settings area for notification forwarding is now called "Notification forwarding" (it was
  "Notifications", which is now the notification center's tab).


## v0.36.0 — Answer Claude Code's permission prompts from your phone

### Added
- **Allow / Deny from the phone.** Turn on Settings › Phone › "AI 세션 승인" on the PC, and while
  you are away from it (no keyboard or mouse for a minute), Claude Code's permission prompts — run a
  command, edit a file, fetch a page — reach your phone as a notification with the command or file
  it is about and **허용 (Allow)** / **거부 (Deny)** buttons. The buttons need the phone unlocked. Come
  back to the PC, or leave it unanswered for 10 minutes, and Claude Code simply asks on the PC as
  usual. Off by default; turning it on adds one hook to your `~/.claude/settings.json` (the previous
  file is kept as `settings.json.homebase.bak`) and turning it off removes just that hook
  (DECISIONS M-48).
- A new notification kind, "AI 세션 권한 요청" (pops up by default), can be reprioritised or turned off
  like the others. While a prompt was just sent with buttons, the plain "waiting for input" alert for
  that session is skipped.

## v0.35.0 — Device group: connect once, connected everywhere

### Added
- **Connecting a device means joining its group.** Pair a phone with one PC or link two PCs, and within a few
  minutes every PC and phone of the group is connected to every other — no more linking PCs pair by pair in
  Settings (DECISIONS M-47).
  - A phone paired with PC1 and PC2 links the two PCs to each other, so each one's dashboard shows the other live.
  - A PC linked to one member links to the rest of the group's PCs, and links are made both ways.
  - A phone joins the group's PCs it is missing and adds them to its PC list.
- Members introduce each other with fresh one-time pairing codes carried over connections that are already
  paired; an introduction never cancels a QR code shown on screen.

### Changed
- **Removing a device removes it from the whole group.** Revoking a phone or unlinking a PC in the tray's Settings
  disconnects it on every PC of the group, and a PC that was off at the time follows when it comes back (kept for
  a week). Pairing it again by hand brings it back. Deleting a PC in the phone app only stops that phone from
  rejoining it.

## v0.34.0 — See your devices from the PC

### Added
- **The tray dashboard is now a device hub.** Click the tray icon: every device is listed on the left — this PC,
  the PCs linked either way, the phones (and the devices your linked PCs see) — and the one you pick fills the
  right side (DECISIONS M-46).
  - **PCs, live, at the phone app's level**: CPU, memory and main-GPU gauges with the last 60 seconds, disk I/O,
    network in/out, ping and temperature, drives, every GPU's VRAM, temperature, power and clock, and the apps,
    processes and work (AI sessions, editors, documents, browser tabs) tabs, sortable by CPU, memory or name.
    App rows open to show their other windows and child processes.
  - Both PCs of a link see each other, whichever side made the link: the PC you linked to opens its live view
    for you, and a PC that linked to you shares its live view while you look at it (it needs v0.34.0 too; an
    older one shows its last CPU, memory and uptime with a note). Views close 10 seconds after you hide the
    window, so nothing is collected meanwhile.
  - **Phones**: their last report — battery level, temperature, health, charger and time to full, memory and
    storage, network, signal bars and Wi-Fi speed, Android version, power saving, heat, Do Not Disturb, whether
    the phone forwards its notifications — and, from this PC, whether it takes this PC's push (and which kinds
    it turned off) and when it was paired.
  - This PC's page shows notification forwarding, phone connection and Telegram as chips (click for Settings)
    and the Task Manager autostart warning. Without the phone connection it falls back to CPU, memory, drives
    and network read by the tray itself.
- App: phones report memory, storage, uptime, Android version, battery temperature, health, charger and time to
  full, power saving, heat, signal, Wi-Fi link speed, notification forwarding and Do Not Disturb to their PCs.
  Nothing changes on the phone's screens.

### Changed
- The dashboard window is resizable (default 980×680) and remembers its size and the device you last looked at.
  It uses the phone app's light console look and Segoe UI with Malgun Gothic for Korean.
- The tray's "viewing this PC" indicator now says "another device" (a linked PC can watch too), and this PC's
  own dashboard does not light it.
- Phones send their state early only when something you would notice changes (battery, charging, network,
  charger, power saving, heat, forwarding, Do Not Disturb, signal); the rest rides along once a minute.

## v0.33.0 — AI coding sessions in detail, and alerts when they need you

### Added
- **AI session detail on the work tab.** Each Claude Code and Codex session now shows what it is
  doing — 작업 중 (working) / 입력 대기 (waiting for you, highlighted and listed first) / 쉬는 중 (idle)
  and for how long — what it is waiting for, the model (and Codex's reasoning effort), how much
  context is in use (a bar for Codex), its permission mode, the last tool it used, the pull request
  it is on and Codex's total tokens. A session left waiting for approval stays listed even if its
  transcript has been quiet for a long time. No prompt, reply or tool argument leaves the PC
  (DECISIONS M-44).
- **"Claude에서 열기" (Open in Claude).** A Claude Code session's card opens that very session on
  claude.ai / the Claude app (Remote Control), where you can type to it from the phone.
- **Alerts when an AI session needs you.** While you are away from the PC (no keyboard or mouse for
  a minute), the phone is notified when a Claude Code session starts waiting for your approval or
  answer, and when Claude Code or Codex finishes a turn that took more than a minute. Two new
  notification kinds, "AI 세션 입력 대기" (pops up by default) and "AI 세션 작업 끝" (rings by default),
  can be turned off or reprioritised like the others (DECISIONS M-45).
## v0.32.0 — Hardening

Collected fixes from the hardening issues opened since v0.13.0 and bugs #2 and #5 (DECISIONS M-39–M-43).

### Security
- **The tray's notification pipe is no longer open to every local account.** `Homebase.NotificationPipe`
  admitted all Authenticated Users, so another account on the PC could inject notifications that the
  service forwarded to your phone. It now admits only SYSTEM, Administrators and the tray's user (#5).
- **`/api/v1/info` through the Cloudflare Tunnel no longer tells anonymous callers the PC name and OS
  version.** Paired phones still get the full answer (M-39).
- The installer locks the data folder to SYSTEM and Administrators before the service first starts.
- A copied pairing code or link is kept out of Windows clipboard history and cloud sync, and is cleared
  from the clipboard when it expires (only if the clipboard still holds it).

### Fixed
- **Alerts raised during a short network outage are sent once the network is back** (retried for up to
  30 minutes) instead of being dropped (#2, M-41).
- **A repeated alert is no longer held back until UTC midnight.** Duplicate suppression compared dates as
  text, so after one alert the same alert (for example a process that went down again) stayed silent for
  the rest of the UTC day instead of for its 10-minute window.
- Windows notifications still being bundled when the service stops (restart or update) are sent, not lost.
- The boot notice is retried when the network changes, for up to 6 hours, when the network comes up
  after the first 16 minutes of retries.
- The service's database access is serialized; several services used one SQLite connection at once.
- A PC address list too long for one push is cut to fit and sent, instead of failing every 5 minutes.
- A corrupt `hubs.json` is moved aside as `hubs.json.corrupt-*` instead of being overwritten.
- A duplicate outbound channel no longer stops the service from starting.
- Tray: `tray-forwarding.log` no longer grows without limit (tray logs roll at 5 MB and keep 3 files),
  and the forwarding "alive" line is written once per quiet hour (was about 2,000 lines a day).
- Tray: Settings and other windows fit short screens (such as 1366×768 at 125%), and dialogs that grow
  stay inside the screen.
- Tray: "업데이트 확인" while an update window is open brings that window forward instead of doing nothing,
  and an update found while the first-run checklist is open is offered when it closes.
- Tray: the Phone tab stops polling the service while Settings is minimized.
- Tray: a reply the service doesn't understand, or an error reply, no longer drops the tray's connection
  or blanks the device list; the service answers unknown requests with "unsupported".
- App: choosing 어둡게 or 밝게 no longer flashes the other background at start (the system splash follows
  it on Android 13+).
- App: a PC whose clock went backwards is heard again: its address pushes are accepted again once 10
  minutes have passed on the phone (M-40).
- App: if Android restarts the app after "install unknown apps" is granted, the update download resumes.
- App: the manual update check says when a new version needs a newer Android, instead of "최신 버전입니다".
- App: the notification permission is not asked again after Android closes the app in the background.
- App: the notification center says once when earlier history could not be read and was reset.
- App: Back from a PC opened with "PC 열기" in the notification center returns to the notification center.
- App: a PC renamed in Windows shows its new name on its card, its screen and its Android notification
  group (aliases are kept).
- App: push handling and notification history writes no longer run on the main thread.

### Added
- `mobile.nvidiaSmi` (default `true`): set it to `false` so a laptop's NVIDIA GPU can power down while a
  phone watches; the GPU card then shows the values Windows reports.
- Tray: checks for updates once a day while it runs (the menu item changes; no popup mid-work).
- Tray: the dashboard and Settings › 알림 warn when Homebase is turned off in Task Manager › Startup apps,
  which silently stops notification forwarding after the next sign-in.
- Tray: the update window says how the last unattended (countdown) install of that version ended: stopped
  at the administrator prompt, failed, or did not take.
- Tray: `C:\ProgramData\Homebase\logs\tray.log` records update checks and choices and onboarding state.
- App: Settings › 업데이트 shows when the app last checked, with a hint when it hasn't for days.
- App: an install not signed with the release key (such as a debug build) explains how to switch to the
  release APK instead of failing at install time.
- App: expanded app cards say "창 N개 더" when an app has more than 8 windows.

### Changed
- An ntfy 507 answer is reported as "phone not subscribed": that phone is paused for 5 minutes and the
  cause is logged once. Telegram errors are classified so only passing failures are retried.
- Transient Telegram polling errors, repeated forwarding failures and `nvidia-smi` failures are logged
  once as a one-line warning instead of a stack trace or a line every few seconds.
- PC-to-PC inbox long polls are capped at 16 at a time, so phones always get a connection (M-42).
- Linking with a connection code stops searching as soon as the PC is found on the tailnet.
- The PC's 40-app list is chosen by foreground, busy (5 % CPU or more) and memory instead of the last
  second's CPU, so apps no longer drop in and out every second.
- Network totals also leave out adapters Windows marks as software, not only known virtual adapter names.
- App: the Processes tab keeps a steady order (recent CPU average, re-ranked every 10 seconds), and app
  and process order is kept when a PC's screen is reopened within 2 minutes.
- App: pull to refresh stops spinning after 4 seconds (slow PCs still update when they answer), and
  pulling again within a minute reuses the last update check instead of asking GitHub again.
- App: the phone reports its state to each PC when it changes or once a minute (was every 15 seconds).
- App: after a minute with no ping reply, the ping cell shows a muted "ICMP 차단 가능" hint instead of a
  red 100 % loss.
- App: the "받을 알림" description says that kinds turned off on every phone don't go to Telegram either.
- App: the Play build no longer carries the GitHub update address, and Play bundles include native debug
  symbols.
- Release: the Windows tests run in CI on every pull request and before each release, the release checks
  that the pairing-link file on jeiel85.github.io lists the release certificate, and pull requests must add
  a CHANGELOG entry under an unreleased version.

## v0.31.0 — Tell PCs apart in notifications

### Changed
- **Each PC has a colour badge.** Every paired PC gets its own colour and the first letter of its
  name (or alias), shown as a round badge on its Android notifications, before its name on the PC
  list and on its notification center cards, so a notification can be matched to its PC at a glance.
  Colours are picked so two PCs don't share one (up to 8 PCs) and stay put when PCs are added,
  re-paired or removed. Notifications relayed from your other devices carry that device's badge
  (DECISIONS M-38).
- **Notifications read sender first.** The small header line now names the PC (or the device a
  relayed notification came from) and then the app or alert kind — "작업실 · 카카오톡",
  "작업실 · 프로세스 감시" — and the bold title is just what the notification says ("홍길동" rather than
  "카카오톡: 홍길동"). Bundles name the PC in the header and the app in the title.
- In the notification center, a relayed notification's header names the device first and the PC it
  came through last ("Galaxy S24 · 카카오톡 · 작업실 경유").

### Known limits
- When Android itself folds four or more Homebase notifications into one collapsed entry, the
  collapsed lines show only titles and text; expand it to see each one's badge. Bundles from one app
  on one PC keep the PC in their header.

## v0.30.0 — Bundled notifications and notification priorities

### Added
- **Notification priorities on the phone.** Settings → 알림 → "알림 우선순위" (Notification priorities)
  sets how each kind of notification (Windows app notifications, watch alerts, event log, PC health
  advice, boot, other devices' notifications) appears: 긴급 (pops up, sound, vibration), 보통 (sound
  and vibration in the shade), 조용히 (silent, in the shade) or 센터에만 (only in the notification
  center, not in the shade), or popup, sound and vibration switched one by one. Apps that sent Windows
  or relayed notifications are listed too, so one app can be set apart from its kind (for example,
  messenger pops up, everything else stays quiet). Choices apply from the next notification and stay
  on the phone; the PC is not involved (DECISIONS M-37).
- **Bundling.** With "같은 출처끼리 묶기" (Bundle same source, on by default), notifications from one
  app (or one alert kind on one PC) fold into one group in Android's notification shade, keeping the
  newest 8 there; the notification center keeps them all. Tapping the group opens the notification
  center. In the notification center itself, a day's notifications from one source fold into one card
  that lists the newest three lines and opens to show all of them.

### Changed
- **Other devices' notifications no longer pop up by default.** Notifications relayed from your other
  phones and PCs were shown like PC alerts (heads-up with sound), and each one was posted separately,
  so a busy group chat filled the shade with expanded entries. They now ring in the shade without
  popping up, bundled per device and app. PC alerts still pop up. Change either in the new settings.
- Notification center cards are shorter when closed (one title line, two body lines), and the title
  no longer repeats the app the header already names.
- Changing a priority creates a new Android notification channel for that app and PC; sound or other
  details changed in Android's own settings for the old channel start over. An app or PC turned off in
  Android's settings stays off.

## v0.29.0 — GPU, drives, temperature and ping on the phone

### Added
- **GPUs on the PC screen of the phone app.** Each GPU gets a card with its load (meter and the last
  60 seconds), the video memory in use (for an integrated GPU, the system memory it uses), and its
  temperature, power, fan and clock where the PC can read them. Any GPU maker works: the values come
  from Windows itself (the same source as Task Manager), without a kernel driver. On NVIDIA cards the
  Agent also runs `nvidia-smi` while a phone is watching, for power in watts and clocks. On a laptop
  this keeps the NVIDIA GPU awake while you watch (DECISIONS M-34).
- **Drives, internet ping and temperature.** Fixed drives with a fill meter and the space left; a ping
  to 1.1.1.1 every 2 seconds with the last result, the one-minute average and the loss (set
  `mobile.pingHost` to another host, or to `""` to turn pinging off); the CPU temperature (or, with the
  default sensors, the board temperature) with its history; and the CPU model name.
  Like the rest of the live view, all of this is read only while a phone is watching.

### Fixed
- **The network speed on the phone no longer counts traffic twice.** Tailscale, VPN, Hyper-V/WSL and
  VMware adapters were added to the physical Wi-Fi or Ethernet adapter that carries the same traffic,
  so that traffic was counted twice (watching over Tailscale counted the live view's own traffic on
  both adapters). Only physical Wi-Fi and Ethernet adapters count now (DECISIONS M-35).

## v0.28.0 — PC aliases

### Added
- **Give each PC your own name on the phone.** In the phone app, a PC card's menu has "별칭 지정"
  (Set alias). The alias replaces the Windows computer name (such as `DESKTOP-V0JCEPJ`) on the PC
  card, the PC's live screen, its push notifications (and its group in Android's notification
  settings), the notification center and the "via" line of other devices. The computer name stays
  visible in small print under it. Leave the field empty, or tap "원래 이름" (Original name), to go
  back. Aliases live on this phone only: other phones and the PC tray still show the computer name
  (DECISIONS M-36).

## v0.27.0 — Separate Google Play build

### Added
- **A Google Play build of the phone app.** The app is now built per distribution channel: the GitHub
  build (`Homebase-Mobile.apk`) is unchanged and keeps updating itself from GitHub Releases; the Play
  build is updated by Google Play and has no in-app updater, no "install unknown apps" permission and
  no "업데이트" section in settings. The two are signed with different keys, so one cannot be installed
  over the other: to switch, uninstall the app, install the other one and pair your PCs again
  (DECISIONS M-33, `docs/PLAY_RELEASE.md`).

### Changed
- The phone app now targets Android 16 (API 36), which Google Play requires for new apps.

## v0.26.0 — Notification center on the PC

### Added
- **Notification center in the tray.** The tray menu has "알림 센터" (Notification center) with an unread
  count, the dashboard has the same button, and clicking a relayed notification's balloon opens it. It
  lists what your phones and linked PCs sent to this PC, plus this PC's own alerts (event log, watchdog,
  dev server), grouped by day, with a filter per source. Click an entry for its full text. "모두 지우기"
  (Clear all) removes the relayed notifications; this PC's alerts stay because they also serve
  diagnostics. The Agent keeps them for 30 days (relayed ones: at most 500), so nothing is missed while
  nobody is logged on. This PC's own Windows notifications are not added: Windows' notification center
  already has them (DECISIONS M-32).

### Changed
- The Agent's data folder (`C:\ProgramData\Homebase\data`) is now readable only by SYSTEM and
  Administrators. It was readable by every local user, and it now holds relayed notification text.
- This PC's alert log is trimmed to the last 30 days (it used to grow without limit).

## v0.25.1 — Notification badge fix

### Fixed
- **The unread badge on the phone app's bell no longer looks cut off.** The badge was drawn inside
  the bell button, which clips to a circle, so its top-right corner was shaved off along the arc (on
  "99+" the "+" too). It is now drawn on top of the button: a round badge for 1–9, a pill for
  10–99 and "99+", with the number centred. Tapping the badge still opens the notification center.

## v0.25.0 — Notification center

### Added
- **Notification center in the phone app.** A bell at the top of the PC list shows how many pushes
  arrived since you last looked; tap it to see every push this phone received, grouped by day, with
  filters by kind (Windows app notifications, watch alerts, event log…) and by PC. Tap an entry for
  the full text, when the PC sent it, and buttons to open that PC or delete the entry. Pushes stay
  there after you clear them from Android's notification shade, and also when Android notifications
  were turned off. The history is kept on the phone only, encrypted, for 30 days or 500 entries;
  the trash icon clears it, and removing a PC from the app removes its entries (DECISIONS M-31).

### Fixed
- README: the phone app's add button is "기기 추가", and the push switch lives in the app's settings.

## v0.24.0 — Link PCs with a 24-word code

### Added
- **Link two PCs with a 24-word code.** Settings › Phone has a new "코드 복사" (COPY CODE) button next to
  "링크 복사": it copies the pairing as 24 words (the BIP39 list, like Brave Sync) and shows them
  numbered. Paste them into "다른 PC 연결" on the other PC, which finds this one on the same network
  or tailnet by itself and links (DECISIONS M-30). The link still works too, and is the way when the
  PCs only reach each other through Cloudflare. A code lasts as long as the QR: 5 minutes, one use.

### Changed
- The phone app's add button and screen now say "기기 추가" (add device) instead of "PC 추가", and the
  screen explains how other phones and other PCs join.

## v0.23.0 — Your PCs and phones see each other

### Added
- **Every device sees the others.** Each PC now keeps a list of everything paired with it — phones
  and other PCs — with their state: battery and network for phones, CPU, memory and uptime for PCs,
  and whether each one is online. The phone app shows them under "다른 기기" below your PC list;
  the PC shows them in a new DEVICES section of the dashboard. Phones report about every 30 minutes
  in the background and whenever the app checks a PC (DECISIONS M-27).
- **Link two PCs.** Settings › Phone on one PC has a new "COPY LINK" button; paste that link into
  "Link another PC" on the other PC. The two PCs then see each other's state and get each other's
  Windows notifications, and a phone paired with either PC sees both (DECISIONS M-29).
- **Notifications travel between devices.** A notification that reaches one device is shown on the
  others: a PC's Windows notifications reach the PCs linked to it, and — if you turn on
  Settings › 다른 기기 › "이 휴대폰 알림을 PC로 보내기" and allow Android's notification access —
  a phone's notifications appear on its PCs and on the other phones paired with them. Relayed
  notifications go one step only, never loop back, and a phone paired with two PCs gets each once.
  Authenticators, password managers and phone-mirroring apps are left out by default, and any app
  can be left out after it shows up (DECISIONS M-28). The phone can mute these with the new
  "다른 기기 알림" switch under 받을 알림.
- **The work tab shows more than Claude Code.** It now lists Codex sessions (title and folder from
  Codex's own session index), the documents open in Word, Excel, PowerPoint, OneNote, Hangul,
  Acrobat and similar apps, code editors and IDEs with their project, and the active tab of each
  browser window — with the window you're looking at first (DECISIONS M-26).

### Changed
- The "Windows 알림만" shortcut under 받을 알림 is now "앱 알림만" and keeps notifications from your
  other devices on too.

### Notes
- Both sides need this version: an older PC doesn't list devices or relay notifications, and an
  older phone app shows only Claude sessions in the work tab.
- Relayed phone notifications share the push relay's daily allowance (250 a day per phone on
  ntfy.sh) and the PC's forwarding limit (150 a day).

## v0.22.0 — A steady app list

### Changed
- **The 앱 tab says how it is sorted, and you can choose.** Above the cards: "정렬 CPU · 메모리 ·
  이름" with a line saying what the order means. CPU (default) and 메모리 put the app in use first,
  then the heaviest; 이름 is alphabetical and never moves. The choice is remembered.
- **The list no longer reshuffles every second.** The PC sends the apps ranked by the last second's
  CPU, so idle apps traded places on noise. The phone now re-ranks at most every 10 seconds, by a
  smoothed CPU average in bands (idle / 1 / 5 / 15 / 40 %) or by memory in ×1.5 steps, and an app
  must be clearly past a band edge to move; apps in the same band keep their places. New apps still
  appear where they rank, and closed apps leave, right away. The numbers on the cards stay live.
- **App cards keep one height.** Collapsed, each card always has the same rows: name, one window
  title (the one in use), CPU/RAM bars, and a footer with disk (and per-app network where the PC
  measures it) plus window and child-process counts. Before, the disk/network line vanished at zero
  and a second title came and went, so cards — and everything below them — jumped.

## v0.21.0 — Choose which notifications reach the phone

### Added
- **Choose what kinds of PC notification you get on the phone.** Settings → 알림 → "받을 알림" has a
  switch for each kind — Windows app notifications, watch alerts (process, service, website, port),
  event log, PC health advice, boot — and two shortcuts, "모두 받기" and "Windows 알림만". The choice
  goes to every paired PC, which then doesn't send what's off, so muted notifications no longer use
  the push relay's daily allowance. Muting one app or one PC still works in Android's notification
  settings. A kind turned off on every phone is not sent to Telegram instead (DECISIONS M-25).
- The PC needs this version too; with an older PC the phone hides muted notifications itself.

## v0.20.0 — A settings screen for the phone app

### Added
- **Settings has its own screen.** The phone app's PC list is now only the list; a gear button on
  the top bar opens Settings with four sections: notifications (push), display, updates and about.
  The gear shows an amber dot when push is on but Android blocks its notifications.
- **Light or dark, your choice.** Settings → 화면 picks "시스템 설정 따르기" (default), "밝게" or
  "어둡게"; the change applies at once, navigation bar included.
- **About section.** Links to this version's release notes, the Windows installer for another PC
  (latest release), the GitHub repository, a new GitHub issue with the app and Android versions
  filled in, and the open-source licenses. It also states what leaves the phone: the update check
  (GitHub) and end-to-end encrypted push (the distributor's relay) — no ads, analytics or usage data.
- The first-run screen links to the Windows installer for people who haven't set up the PC yet.

### Changed
- Push turning itself on after the first pairing, and the notification-permission prompt, no longer
  depend on the PC list being open; they run on every screen except pairing.

## v0.19.0 — Pull down to refresh

### Added
- **Pull down on the phone app's PC list to refresh.** It checks every PC again right away instead
  of waiting for the next 15-second poll, and checks GitHub for a new app version now instead of
  waiting for the once-a-day check. A short message says whether a new version exists, the app is
  up to date, or the check failed; a new version also shows the update banner. With "업데이트 확인"
  turned off, it only refreshes the PCs and doesn't contact GitHub.
- A version you chose to skip ("이 버전 건너뛰기") is offered again when you pull to refresh, since
  you asked to check. The notification for that version still doesn't repeat.

## v0.18.1 — The phone finds the PC again after a restart

### Fixed
- **A paired phone no longer loses the PC after the PC restarts.** The Cloudflare Quick Tunnel
  address changes on every Agent start (an update, a reboot), and the app only learned new paths
  after it had connected, so a phone that could reach the PC only through the tunnel showed
  "PC에 닿지 않습니다" until it was paired again. The PC now pushes its new paths to paired phones
  (signed per phone, so one PC can't rewrite another's), and a retrying phone picks them up on its
  next try. Needs push notifications on in the app; without them the screen now says to re-pair
  (DECISIONS M-23).
- **Pairing the same phone again no longer leaves a second entry on the PC.** The old entry kept
  receiving every alert, so the phone got each push twice. The PC now removes the earlier pairing
  when the phone registers for push, and cleans up duplicates left by earlier versions when it
  starts (M-24).
## v0.18.0 — Update notifications, phone-viewing indicator

### Added
- **Update notification on the phone.** The Homebase app now checks for a new version in the
  background (still one download of `update.json` a day) and shows a notification once per version;
  tapping it opens the update dialog. Turning off "업데이트 확인" stops the check and clears the
  notification. If notifications are blocked, the setting offers a button to allow them.
- **"A phone is viewing this PC" in the tray.** While a phone has this PC open, the tray icon shows a
  green dot, and the tooltip and the top of the tray menu say so. The PC collects per-process data and
  window reports only during that time.

## v0.17.0 — One settings window

### Changed
- **One settings window.** "Connect phone" is now the first tab of Settings (Phone) instead of a
  separate tray menu item; the tray menu's Settings… and the dashboard's settings button open it.
  The phone tab polls the Agent only while it is in view.
- The Notifications tab now says where forwarded Windows notifications go — the phone, as an
  encrypted push — instead of Telegram, which they no longer reach by default since v0.16.0.

### Fixed
- The phone app's pairing steps, its "remove PC" dialog and the pairing link's install page sent you
  to the tray menu's "Connect phone…", which this release removes; they now point to Settings… → Phone.

## v0.16.0 — Phone push notifications, self-installing updates

### Added
- **Push notifications in the Homebase app.** PC alerts (process/service/HTTP/port down, event log,
  AI advice), the boot notice and forwarded Windows notifications arrive as phone notifications via
  UnifiedPush. Install a distributor app such as [ntfy](https://ntfy.sh/) (free, no account); the app
  turns push on by itself when a PC is paired. Payloads are end-to-end encrypted (RFC 8291), so the
  push server only relays ciphertext. Notification channels are split per PC and per source app, so
  you can mute one app on one PC in Android settings.
- `POST`/`DELETE /api/v1/push` for the app to register its push endpoint with each PC.

### Changed
- **Push first, Telegram as fallback.** Alerts and the boot notice go to the phone first; Telegram is
  used only when no phone is registered or push fails. Telegram stays for the transition (DECISIONS M-19).
- **Windows notification forwarding is on by default** and never goes to Telegram (plaintext cloud)
  unless `notificationForwarding.telegramFallback` is set. Notifications from one app are bundled for
  60 s and capped at 150 pushes a day per PC (ntfy.sh allows 250 a day per phone, shared by all PCs). Password managers and
  authenticators are always blocked — the tray now applies the configured block list too.
  An existing `"enabled": false` in your config is kept.
- The tray's "send test message" goes through the Agent (phone push first) when the Agent is reachable.
- **The startup update popup now installs on its own after 60 seconds.** The Update button counts
  down (`UPDATE NOW (60)`); pressing Later, Skip this version or closing the window stops it. The
  install still asks for administrator approval. If an unattended install of a version doesn't
  take, that version's popup waits for a click at the next launch instead of counting down again.
  A manual "Check for updates" never counts down.
- **The update download window can be minimized.** It now has a taskbar button and a minimize
  caption button; the download keeps going, and the window comes back to the front when the
  administrator prompt is next.

### Notes
- **Push needs both the PC and the app on v0.16.0.** Until both are updated, alerts keep going to
  Telegram as before. Phones without Google Play services can use the F-Droid build of ntfy; give it
  a battery-optimization exemption so notifications are not delayed.

## v0.15.0 — Phone connection without Tailscale, console look, tray settings

### Added
- **Tailscale is now optional — three connection paths from one QR code.** Besides Tailscale, the
  phone can connect directly on the same LAN (TLS with a pinned certificate; firewall rule limited
  to the local subnet, the Private network profile and the Agent executable) or from anywhere
  through a Cloudflare Tunnel (a named tunnel with your token, or a Quick Tunnel; `cloudflared` runs
  as a child process of the Agent). The app picks the path automatically — LAN on the same subnet,
  Tailscale when its VPN is on, otherwise Cloudflare — and falls back to the others if one fails.
  Settings: `mobile.lan`, `mobile.tailscale`, `mobile.cloudflare`.
- **"Connect phone…" window shows each path's status**, lets you turn paths on or off, installs a
  missing Tailscale or `cloudflared` with winget, warns when Windows has classified the LAN as
  Public (the LAN path is blocked until it is Private), and reissues the QR when the paths change.
- **Pairing QR opens with the phone's own camera.** The QR is now a link
  (`https://jeiel85.github.io/homebase/pair/#…`). With the app installed it opens the pairing screen
  pre-filled (you still tap Connect); without it, an install page shows the PC name, the time left
  and an APK download button. The connection details stay after the `#` and are never sent to the
  web server. The in-app scanner still reads the old JSON QR codes.
- **Console look shared with the tray.** Carbon instrument panel with segmented CPU/RAM arc gauges
  and 60-second history, live disk/download/upload traces, per-app CPU and RAM bars, the foreground
  window marked with an amber rail, and a status lamp per PC. Light and dark themes; work sessions
  (today: Claude Code) sit in a generic "작업" tab.

### Changed
- **Tray: status and settings are separate.** "Open Homebase" (left click) is a read-only dashboard —
  CPU/RAM/disk gauges plus a Telegram / forwarding / phone summary. The new **Settings…** window has
  one tab per area (Telegram, Notifications, Watch list, Updates); each says what it does, shows the
  current state, and marks every button that asks for administrator approval with the Windows UAC
  shield and a note on what restarts. Notification forwarding no longer elevates on a checkbox click
  (stage it, then Apply), the app list is "checked = forward", and the watch list shows unsaved
  changes. The bot token / chat ID moved from the welcome window to Settings; the welcome window is
  now a setup checklist ("Setup checklist" in the menu).
- **Tray text follows the bot's language** — Korean or English from `agent:language`, else the OS
  display language. The menu item is now "Connect phone…".

### Notes
- **The v0.14.0 app cannot read the new pairing QR.** Update the app (in-app update, or install the
  new `Homebase-Mobile.apk`) before pairing a PC on v0.15.0.

## v0.14.0 — Homebase Mobile: live multi-PC monitoring

### Added
- **Android app (`Homebase-Mobile.apk`).** Pair any number of PCs by QR code, pick one from the list,
  and watch it live: open windows (Chrome shows each window's active tab), per-app CPU / RAM / I/O /
  network (an app's window-less child processes are summed in, e.g. a terminal running an agent),
  the top 30 processes, and recently active Claude Code session titles. Refreshes every second.
- **Tailscale-only, serverless connection.** The phone talks straight to the PC's Tailscale address
  (MagicDNS name or fixed 100.x IP). The Agent listens only on that address, behind a firewall rule
  limited to 100.64.0.0/10 and the Agent executable — nothing is opened to the internet or the LAN.
- **"Connect Phone…" in the tray menu** — one admin prompt to enable, then a one-time QR code (5
  minutes) and a list of paired phones you can revoke.
- **In-app sideload updates** (ported from Markleaf): daily check of the release's `update.json`,
  SHA-256-verified download, handed to the Android installer.
- **PC update popup.** When the tray starts and a newer release exists, it now opens an update
  window with that version's release notes and three choices: **Update now**, **Skip this version**
  (not asked again until a newer release), or **Later**. The startup check also retries while the
  network is still coming up after sign-in. "Check for Updates" in the tray menu and dashboard opens
  the same window, even for a skipped version.

### Notes
- Collection runs only while a phone is watching; otherwise the feature adds no measurable load.
- Off by default (`mobile.enabled: false`). Per-process network needs the Agent running as the
  service (ETW); Claude session reading can be turned off with `mobile.claudeSessions: false`.

## v0.13.2 — Reliable boot notification

### Fixed
- **Boot notification now survives a slow network at startup.** The Agent service starts before the
  network/DNS is ready, so the single send attempt failed on nearly every boot ("No such host is
  known (api.telegram.org)") and the "PC booted" message silently never arrived. The notification now
  sends in the background and retries with backoff (5s, 10s, 20s, 40s, then every 60s, about 16
  minutes in total) without delaying Agent startup. A runtime-state database error no longer stops
  the send, and a failure to record the send time no longer triggers a duplicate message.

## v0.13.1 — Single-instance guard

### Fixed
- **Prevent duplicate instances.** The tray app and the Agent now refuse to start a second copy of
  themselves. The tray uses a session-local mutex (one tray per signed-in user), so autostart racing
  a manual launch — or a relaunch after an update — no longer stacks duplicate tray icons and pipe
  clients. The Agent uses a global mutex as a backstop against a second console-launched instance
  double-polling Telegram.

## v0.13.0 — Transport-neutral outbound routing

### Changed
- **Internal refactor: alerts and notification forwarding now route through a transport-neutral
  outbound layer.** `AlertDispatcher` and `NotificationForwardingService` no longer depend on
  `ITelegramClient` directly; they deliver through a new `IOutboundRouter` / `IOutboundChannel`
  abstraction (new `LocalOpsBot.Protocol` project + `Core/Delivery`), groundwork for future device
  channels. **Telegram output for automatic alerts is byte-for-byte unchanged.**
- **Notification forwarding message format changed.** Forwarded Windows notifications now render as
  `ℹ️ <b>App: Title</b>` + body, instead of the previous `🔔 <b>App</b>` with `Title:` / `Body:`
  labels.

## v0.12.0 — Configure monitors from the dashboard

### Added
- **Monitor configuration in the dashboard.** A new MONITORS card lets you set what the bot watches
  — processes, Windows services, HTTP endpoints, and TCP ports (one entry per line) — instead of
  hand-editing the config file. Saving applies with a single administrator prompt and restarts the
  Agent. This is what `/process`, `/services`, `/http`, and `/ports` report on, so those commands are
  now configurable without touching JSON.

## v0.11.0 — AI error interpretation + one-click Ollama

### Added
- **AI interpretation of error alerts.** With `eventLog.llmInterpret` enabled, each Windows
  event-log Error/Critical alert is run through the local LLM (Ollama), which appends a
  plain-language "what this likely means + what to check" note in your language. Best-effort — a
  disabled or offline LLM just sends the alert without the note.
- **One-click Ollama start.** The onboarding AI section now detects an installed-but-not-running
  Ollama and shows a START OLLAMA button that launches it and registers it to run at login — so it
  survives a reboot (the reason it kept showing "not detected").

### Fixed
- `/ping` printed the time as `+09:00ST`; it now shows `KST` (the format string was treating `K` as
  the offset designator).

### Security
- The bot token no longer lands in the Agent log. HttpClient request logging prints the full
  Telegram URL (token included) at Information — that category is now dropped to Warning.

## v0.10.1 — App selection is an exclude-list

### Changed
- Notification app selection is now an **exclude-list**: check the apps you do NOT want forwarded
  (e.g. Phone Link / 휴대폰과 연결, to stop a feedback loop). Everything else forwards — including
  apps that first show up later — so a new app is never silently dropped. (v0.10.0 shipped this as
  an allow-list, which would have hidden notifications from any app you hadn't explicitly checked.)

## v0.10.0 — Choose which apps forward, and only new notifications

### Added
- **App selection for notification forwarding.** The dashboard now lists the apps that have sent
  notifications; check the ones you want forwarded (none checked = forward everything). This breaks
  notification feedback loops — leave a phone-mirroring app like "Phone Link" (휴대폰과 연결)
  unchecked so its mirrored Telegram messages don't bounce straight back and pile up. Changes apply
  within a few seconds with no administrator prompt and no restart (the selection lives in a
  per-user file).

### Changed
- Forwarding no longer dumps the existing notification backlog when it starts — only notifications
  that arrive after forwarding is running are sent, one at a time.

## v0.9.1 — Notification forwarding actually delivers now

### Fixed
- **Notification forwarding could never reach Telegram.** The Agent runs as LocalSystem and created
  its notification pipe with the default security, which denied the (non-elevated) tray's connection
  — "Access to the path is denied". So the tray captured notifications correctly but they silently
  never crossed to the Agent. The pipe now grants the interactive user connect/write access, so
  forwarded notifications get through. (Forwarding shipped in v0.9.0 but had never actually worked.)

### Added
- The tray's forwarding pipeline now writes a diagnostic log to
  `C:\ProgramData\Homebase\logs\tray-forwarding.log` (notification-access status, poll activity,
  errors), so this headless feature can be diagnosed instead of failing invisibly.

## v0.9.0 — Update progress, dashboard update check, and working notification forwarding

### Added
- **Download progress.** The tray auto-update now shows a themed progress window with a live
  percentage while it downloads, then a "Verifying…" and "Installing…" phase, instead of a silent
  balloon tip. Closing the window (or Cancel) stops the download.
- **Update check from the dashboard.** The dashboard has a new UPDATES card showing the current
  version with a "Check for updates" button, so updating no longer requires the tray right-click menu.
- **Notification forwarding actually runs now.** The tray-side pipeline (Windows toast listener →
  filter/mask → named pipe → Agent → Telegram) is wired up and starts when the feature is enabled —
  previously the pieces existed but were never started, so nothing was ever forwarded. Sensitive
  content (OTP codes, passwords, tokens) is masked by default.

### Changed
- **The "Enable notification forwarding" checkbox now persists.** It reads the current setting when
  the dashboard opens, and toggling it saves to the machine config (one administrator prompt) and
  restarts the Agent and tray so the change takes effect. It used to be a cosmetic control that
  never remembered its state.
- The update flow is shared between the tray menu and the dashboard, so both behave identically.

### Fixed
- The auto-update apply step now retries file copies a few times, so a binary that stays briefly
  locked (antivirus scan, lingering handle) right after the old version exits no longer fails the
  whole update.

## v0.8.6 — Quieter, configurable event-log alerts

### Added
- Event-log alerts are now prioritized and configurable, so a busy PC no longer floods Telegram:
  - A recurring error (same source + event id) alerts at most once per `eventLog.repeatSuppressMinutes`
    (default 60 minutes); Critical events are never suppressed.
  - `eventLog.alertLevels` picks which levels actually push an alert (default Critical + Error) —
    separate from `eventLog.levels`, which still controls what is read and shown by `/events`.

### Fixed
- Event-log list settings (`levels`, `alertLevels`, `logs`, provider filters) can now be narrowed,
  not only extended — the configuration binder used to append your values onto the built-in defaults.
- Event-log alert text is localized (Korean when the bot language is Korean), matching the other alerts.

## v0.8.5 — Rounded window corners and a drop shadow

### Changed
- The tray windows now have Windows 11 rounded corners and a drop shadow (asked of DWM), so the
  custom title bar sits in a proper window frame instead of a hard-edged rectangle. Dragging and
  Aero-Snap are unchanged; on Windows 10 the corners simply stay square.

## v0.8.4 — Auto-update actually installs now

### Fixed
- "Check for Updates → Download & Install" from the tray now works. The tray runs without admin
  rights, so its update helper couldn't write to `Program Files` or restart the service and failed
  silently. It now asks for administrator approval (UAC) before applying, shows a download
  notification, brings the tray back after the update, and tells you if you decline the prompt.

> **One-time note:** this fix lives in the updater itself, so v0.8.3 and earlier can't pull it
> automatically — reinstall once with the v0.8.4 `Homebase-Setup.exe`, and in-app auto-update works
> from then on.

## v0.8.3 — Themed window title bars

### Changed
- The tray windows (dashboard, welcome, and the update dialog) now wear a custom Homebase title
  bar — a carbon caption with the app icon, the title, and themed minimize/close buttons — instead
  of the default Windows chrome, so the whole window matches the app. Dragging, Aero-Snap and the
  taskbar keep working natively via WindowChrome; the fixed-size windows show minimize + close
  (dialogs show close only).

## v0.8.2 — Consistent theming across the tray UI

### Changed
- The tray now themes the controls that were still showing as plain Windows defaults: the bot-token
  and chat-ID text fields, the notification-forwarding checkbox, the disk list text, and the
  scrollbars all follow the Homebase look now.
- The update-check prompts are a themed Homebase dialog (carbon header, signal/carbon buttons)
  instead of a bare system message box.

## v0.8.1 — Tray dashboard no longer vanishes on click

### Fixed
- Clicking the tray icon now reliably opens the dashboard and keeps it open. It used to hide itself
  the instant it lost focus — which happened immediately when opened from the tray icon, so it only
  ever flashed as an empty window and disappeared. The dashboard now stays until you close it, comes
  to the front on a tray click, and only toggles shut when it is already the active window.

## v0.8.0 — Temperature: driver-free by default, full sensors opt-in

### Changed
- Temperature monitoring now defaults to a **driver-free WMI/ACPI sensor**, so a fresh install no
  longer loads the WinRing0 kernel driver that Windows Defender flags as vulnerable
  (`VulnerableDriver:WinNT/Winring0`). Controlled by the new `temperature.source` key (`"Wmi"` by
  default). WMI exposes only coarse ACPI zone temperatures — and many desktops don't expose them at
  all — so temperatures may be blank; use the opt-in below for full sensors.
- `/diagnostics` now reports the active temperature backend and live sensor count (e.g.
  `Wmi, 0 sensors`), so an empty temperature reading is self-diagnosable.

### Added
- **Opt-in full sensors:** run `enable-temperature.ps1` as administrator to switch to
  LibreHardware (per-core CPU / GPU / board sensors). It registers a Defender exclusion for the
  driver and restarts the service; `-Disable` reverts to WMI and removes the exclusion, and
  uninstall removes it too. The script warns when Memory Integrity / the vulnerable-driver
  blocklist is active, since the driver may then be blocked from loading regardless of the
  exclusion.

## v0.7.5 — Bot replies in your language

### Added
- All bot responses are now localized, not just AI advice: command output (`/status`, `/help`,
  `/disk`, `/diagnostics`, and the rest), automatic alerts (process/service/endpoint/port down and
  recovered), the boot notification, and the active health-advice message. English is the default;
  set `agent:language` to `"ko"` for Korean, or leave it empty to follow the OS display language
  automatically.

### Changed
- `/advise` now replies in the same language as the rest of the bot: when `llmAdvisor.language` is
  empty it follows `agent:language` (or the OS display language) instead of only the OS language.

### Fixed
- The boot notification timestamp shows a literal `KST` label again instead of a mangled
  `+09:00ST` (the format string was treating `K` as a UTC-offset specifier).

## v0.7.4 — Faster advice and reply language

### Added
- Advice can reply in your language: set `llmAdvisor.language` (e.g. `"Korean"`), or leave it
  empty to follow the OS display language automatically.

### Changed
- `/advise` and automatic advice are much faster on repeat calls: the model is kept warm between
  calls (`keep_alive`) and the reply length is capped (`maxTokens`), avoiding the slow model-load
  each time (measured ~7s cold vs ~1.2s warm on `llama3.2:1b`). Both are tunable under `llmAdvisor`.

## v0.7.3 — Full Homebase rebrand (service, binaries, folders)

### Changed
- Renamed to Homebase everywhere it is visible: the install folder (`C:\Program Files\Homebase`),
  the Windows service (`Homebase.Agent`), the executables (`Homebase.Agent.exe`,
  `Homebase.Tray.exe`), the data/config folder (`C:\ProgramData\Homebase`), and the bot-token
  environment variable (`HOMEBASE_TELEGRAM_TOKEN`). Reinstall with the new setup to pick it up.

## v0.7.2 — Cleaner install folder; repo renamed to homebase

### Changed
- The installer always offers the standard default folder (`C:\Program Files\LocalOpsBot`) and no
  longer pre-fills a previously-used location, so a stale install path can't carry over.
- The project repository moved to `github.com/jeiel85/homebase`; download, one-line install, and
  auto-update links now point there (GitHub redirects the old URLs).

## v0.7.1 — Uninstall fully removes the agent

### Fixed
- Uninstalling now stops and removes the Windows service, clears the bot-token environment
  variable, and unregisters tray auto-start. The service was created outside the installer's
  file tracking, so a plain uninstall used to leave it running — and still sending alerts.

### Changed
- The service and tray now run in place from the install folder instead of being copied to a
  separate hardcoded location, so there is a single, cleanly-removable install.

## v0.7.0 — Set up Telegram from the app, not the installer

### Changed
- Setup no longer asks for your Telegram bot token and chat ID. The installer just installs the
  service and tray; you enter your credentials on first run in the Homebase welcome window and
  click **Save & apply** — a single admin prompt applies them and restarts the service. Change
  them any time from the same place.
- The Agent now starts and runs idle when no token is configured yet, instead of failing at
  startup — so a fresh install stays healthy until you finish setup in the tray.

> **Upgrade note:** reinstall once with the new `Homebase-Setup.exe` to get the in-app setup flow.
> Your existing token and chat ID are preserved; you can update them from the tray afterwards.

## v0.6.0 — Local AI Health Advice (Ollama)

### Added
- `/advise` — ask a local LLM (Ollama) for plain-language health advice about your PC's current
  state (CPU/RAM/disk/network + recent alerts), e.g. "CPU has been pegged, check for a runaway
  process". Nothing is bundled: it talks to a local Ollama server configured under `llmAdvisor`
  (endpoint/model), and falls back to a friendly setup hint when no server is reachable.
- Temperature monitoring: CPU/GPU/board sensor readings now show in `/status` and feed `/advise`,
  so an overheating component is something the advisor can actually flag. Read via
  LibreHardwareMonitor inside the Agent (the elevated service; the tray can't read sensors);
  machines that expose no sensors are handled gracefully, and implausible sentinel readings
  (e.g. a `255°C` "not ready" value) are filtered out. Set `temperature.enabled` to `false` to
  skip collection entirely — for instance if antivirus flags the kernel driver.
- Active health advice (opt-in): a background monitor watches CPU, memory, disk, and temperature,
  and when a threshold stays breached it asks the local LLM for advice and sends it to Telegram —
  so you hear about a hot or overloaded PC without running `/advise` yourself. Off by default;
  enable and tune it under `advisorAlerts` (per-metric thresholds, poll interval, a sustained-breach
  count, and a cooldown that caps how often advice is sent). Advice flows through the existing
  mute/dedup/rate-limit path, and the LLM is only called once a breach persists past the cooldown.
- Ollama setup onboarding: the Tray welcome window now checks whether the local Ollama server is
  running and whether the configured model is pulled, and guides you accordingly — a "Get Ollama"
  link when it isn't reachable, or a one-click "Run pull" for the missing model — so `/advise` and
  automatic advice are easy to turn on. Read-only and non-elevated, like the rest of onboarding.

### Changed
- Release assets are renamed to the Homebase brand: `Homebase-Setup.exe`, `Homebase-Setup.zip`,
  and `Homebase-Setup.zip.sha256` (previously `LocalOpsBot-Setup.*`). Internal names — the
  install folder, Windows service, and binaries — are unchanged.

> **Upgrade note:** the auto-updater in v0.5.1 and earlier looks for the old
> `LocalOpsBot-Setup.zip` asset, so it cannot bridge this rename. Update **once manually** by
> downloading the new `Homebase-Setup.exe`; auto-update resumes normally from then on.

## v0.5.1 — /events Fix & Event Log Failure Logging

### Fixed
- `/events` now shows the actual most-recent events. It previously shared the alert poller's
  resume bookmark, so it usually returned "No recent events" and could even hide events from
  the alert pipeline; it now reads independently, without touching poller state.

### Changed
- Windows Event Log read failures are now logged (once per failing log, plus a recovery note)
  instead of being silently swallowed.

## v0.5.0 — Event Log Bookmarks & Poll Diagnostics

### Added
- `/diagnostics` now reports the last successful Telegram poll time and the current
  consecutive-poll-failure count, so you can tell at a glance whether polling is alive.

### Changed
- Windows Event Log polling resumes from a bookmark instead of re-scanning the whole log
  every cycle — much cheaper on large logs, with identical alerting behaviour.

### Fixed
- The `/diagnostics` header now reads "Homebase" (the last stray "LocalOps" label).

## v0.4.0 — Homebase: Redesign, Onboarding & Readable Replies

### Fixed
- Command replies (`/status`, `/help`, …) no longer show raw `<b>`/`<code>` tags. The
  Telegram client now applies the configured `parse_mode` (HTML) even when the caller
  passes no options — previously only alerts/boot messages set it, so command replies
  went out unformatted.

### Added
- The tray **Settings** window is now a live dashboard: Agent service status (running /
  stopped) plus real-time uptime, CPU, RAM, network, and per-drive disk usage, refreshed
  every 3 seconds from the same collectors the bot uses.
- **First-run onboarding**: a welcome window checks connection readiness (Agent service,
  bot token, chat allowlist), sends a test Telegram message to verify end-to-end, and
  guides setup for anything missing. Shown once per user, reopenable from the tray's
  "Setup / Welcome" menu. Read-only — it never writes config, so it needs no elevation.
- **Homebase visual identity**: a Nintendo-2001 "console chrome" theme across the tray UI,
  and a proper multi-resolution app / taskbar / tray icon (replacing the runtime-drawn glyph).

### Changed
- About box shows the actual assembly version instead of a hardcoded `v1.0.0`.
- Rebranded **LocalOps Bot → Homebase** across the tray UI, installer, and docs (the
  internal service and binary names are unchanged, so existing installs upgrade cleanly).

## v0.3.0 — Streamlined Release & Hardened Updates

### Changed
- Slimmed the release to 5 clearly-named assets: `LocalOpsBot-Setup.exe` (installer),
  `LocalOpsBot-Setup.zip` (manual install), its `.sha256`, `bootstrap.ps1`, and
  `appsettings.example.json`. Removed the standalone Agent/Tray zips and duplicated
  scripts that cluttered the release page.
- Release notes now lead with a "which file do I download?" guide.
- Rewrote the README install section around the installer; corrected the runtime
  prerequisite (the build is self-contained — no separate .NET runtime needed).

### Hardened (auto-update)
- Verify the SHA-256 of every downloaded update before applying it; abort on mismatch.
- Report update download/apply failures back to the user instead of silently swallowing them.
- The apply step now logs to `update.log`, waits for the Agent to exit, verifies the new
  binary is present, and restarts the service on failure so a botched update never leaves
  the monitor down. Both Agent and Tray are updated (previously the Tray was missed).
- Pin auto-update to the `LocalOpsBot-Setup.zip` asset instead of "the first .zip".
- Stamp the version from the git tag at build time so update checks compare correctly.

### Added
- Unit tests for the updater (asset selection + checksum verification).

## v0.2.0 — Runnable + Automatic Alerts

### Fixed (runnability)
- Fix DI circular dependency (Help command) that crashed the Agent on startup
- Register missing `IHostInfoProvider`; gate toast-forwarding services behind config
- Load config from ProgramData/executable folder + `LOCALOPSBOT__` environment variables
- Resolve `ENV:` token indirection in the Telegram client
- Align `setup.ps1` config schema with the code; unify the Windows service name
- Initialize Serilog file logging (was referenced but never wired up)

### Added
- Automatic alerts for process / service / event-log / HTTP / TCP-port issues, with recovery notifications
- `AlertDispatcher` as the common alert path, wiring mute / dedup / rate-limit policy
- `/diagnostics`, `/http`, `/llm` commands

### Hardened
- De-duplicate event-log config arrays; make monitor intervals config-driven (`collectors`)
- Baseline the event-log first poll to prevent alert storms on restart
- Actually drop block-listed toast notifications (Tray drop + Agent double-check)

## v0.1.0 — Initial Release

- Telegram bot with /ping, /status, /uptime, /disk commands
- Windows process and service monitoring
- Windows Event Log watch
- Boot notifications with dedup
- Windows Toast notification forwarding with filtering and masking
- Alert policy with dedup, rate limiting, and mute
- Developer environment monitors (HTTP endpoints, TCP ports)
- SQLite persistence for command logs, alerts, and runtime state
- WPF system tray app with settings UI
- Self-contained release packages for Agent and Tray
- PowerShell installer with service recovery and Tray auto-start
- GitHub-based auto-update system
