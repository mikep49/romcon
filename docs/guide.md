# RomCon guide

Everything the [README](../README.md) leaves out.

- [Features](#features)
- [Managing phones](#managing-phones)
- [Updates](#updates)
- [Tailscale](#tailscale)
- [Security](#security)
- [Limitations](#limitations)
- [Linux](#linux)
- [Development](#development)

## Features

### Trackpad

- One finger moves the pointer, with adjustable speed and acceleration.
- Tap to left-click, two-finger tap to right-click, three-finger tap to middle-click.
- Two-finger scroll, vertical and horizontal, with momentum and a natural/traditional switch.
- Double-tap and drag to drag (selecting text, moving windows), like a laptop touchpad.
- Pinch two fingers apart or together to zoom. Like a precision touchpad, this holds Ctrl and turns the mouse wheel a notch at a time, so it zooms browsers, File Explorer, Office and anything else that zooms with Ctrl and the wheel.
- Swipe three or four fingers, like on a precision touchpad:
  - Up for Task View (Win+Tab).
  - Down to show the desktop (Win+D).
  - Sideways with three fingers to switch apps. Alt stays held while your fingers are down, so the app switcher stays open: keep moving the same way to go further back through your apps, or back the other way. Lift your fingers to switch.
  - Sideways with four fingers to switch virtual desktops, one per swipe. The desktops follow your fingers, so swiping left brings in the desktop to the right.

  Settings, Mouse can swap what three and four fingers do sideways, and turn pinching or swiping off.
- A scroll bar down the right side of the pad: slide one finger along it to scroll.
- Optional Back and Forward buttons along the bottom of the pad. They're a mouse's side buttons, so they go back and forward in browsers, File Explorer and most other apps. Turn on either or both under Settings, Mouse.
- Optional desktop buttons along the top of the pad: 1, 2, 3 and so on, one for each of the PC's virtual desktops (the ones Task View shows), with the one on screen picked out. Tap one to go straight to it. They only appear while the PC has more than one desktop, and follow along as you add, remove or switch desktops on the PC. Turn them on under Settings, Mouse.
- Haptic feedback, like a laptop's haptic touchpad: a click when you tap, a firmer one for right and middle clicks, and a click as a drag starts with a lighter one as you let go. The Left, Right and Middle buttons on the bottom bar click down and up the same way, and keys click too. The scroll bar ticks like a mouse wheel as you slide along it, and pinching and switching apps tick at each step.
- Turn haptics off, or set how strong they are, under Settings, Haptics. Each step of the slider clicks at its strength, so you can pick one by feel. From Android 13, Android's own *Touch feedback* (under Sound & vibration) also has to be on; the Haptics page says when it isn't.

### Bottom bar

- Keyboard, Windows key and Shortcuts sit under the pad by default.
- Choose your own buttons, up to five, and their order in Settings: Keys, Media (opens the panel on its play, skip and volume keys), Send text, Switch app, Task View, Show desktop, Esc, Enter, Copy, Paste, play/pause, volume, mute, and Left / Right / Middle click (hold one and move with another finger to drag).
- Make your own buttons under Settings, Bottom bar, Your shortcuts. Each one presses a hotkey you pick on the PC, such as Alt+Space to open Flow Launcher or Raycast. It can also press several hotkeys one after another, like Ctrl+K then Ctrl+C, with a wait of up to a minute between any two: F12, half a second, then F8, say. While a button waits, it stays lit; tap it again to stop it. The keys you can pick are Ctrl, Alt, Shift and Win with any letter, number, F1–F24, symbol, number-pad, arrow, editing or media key. A modifier key can also be pressed on its own.
- Need more than five? Put Folder on the bar. Tapping it opens a tray just above the bar with up to 15 more buttons, built-in or your own, and they work just like the ones on the bar. The tray stays open while you use it; tap Folder again or press Back to close it. Choose what goes in it under Settings, Bottom bar, with the folder button beside each one, and change its order or take buttons out under In the folder.
- Give a button a name and an icon: one of the built-in icons, or a picture from your phone, such as the app's logo. A new button goes on the bar if there's room, or else in the folder. Your buttons also appear at the start of the Shortcuts panel, so ones that don't fit on the bar are still a tap away.

<p align="center">
  <img src="images/phone-shortcut-editor.png" width="250" alt="Editing a shortcut named Launcher: it presses Alt+Space and has a rocket icon">
</p>
<p align="center"><em>A shortcut that opens a launcher with Alt+Space.</em></p>

### Keyboard

- The phone keyboard types straight into the PC. Autocorrect is off and Backspace always reaches the PC.
- A box above the phone keyboard shows what you type.
- The phone keyboard closes when you press its Enter key, so the trackpad is back in reach. To type several lines, turn that off under Settings, Keyboard. Enter on a hardware keyboard never closes it.
- Text is sent as Unicode, so accents, other scripts and emoji work whatever the PC's keyboard layout is.
- Ctrl, Alt, Shift and Win latches: tap one for the next key, long-press to lock it.
- Keys panel: Esc, Tab, arrows (hold to repeat), Home/End, PgUp/PgDn, Delete, F1–F12, media and volume keys.
- Shortcuts: copy, paste, undo, Alt+Tab (tap again to move through windows), Task View, Show desktop, Task Manager, close window, snip, and more.
- *Send text* types a whole block at once (links, passwords, pasted text). Its *Copy to PC* button puts the text on the PC's clipboard instead, to paste there yourself; the message that follows has a *Paste* button that presses Ctrl+V on the PC.
- *Copy PC clipboard*, in the menu at the top right, copies the text on the PC's clipboard to the phone's. The PC notes each of these in its activity log, without the text. Both need a RomCon on the PC that has them; the phone tells you when it doesn't.
- A hardware keyboard paired to the phone works too.

### Media controls on the lock screen

- While a paired PC is playing something (a YouTube video, Spotify, any player Windows knows about), the phone shows media controls on its lock screen and with its notifications: the title and artwork, play/pause, a seek bar, 10-second back and forward buttons, and the PC's volume. The 10-second buttons appear when the player supports seeking; otherwise, previous/next track buttons appear where supported. On older Android versions, expand the notification to see the volume buttons.
- They appear when playback starts and go away when it stops. A paused player keeps them for 10 minutes, so you can resume.
- While the PC is playing, the phone's volume buttons change the PC's volume. This can be turned off.
- You don't need to open the app. After pairing, the phone stays connected to the PC in the background, also after a restart. That connection can't control the pointer or keyboard, and it sends nothing while nothing changes, so the phone can sleep.
- To have it stop a while after you close the app, choose how long it stays (30 minutes to 8 hours) under Settings, Media controls. It starts again when you open the app. The default is no limit.
- Android requires a notification for an app that stays connected like this. It's silent and never on the lock screen. To hide it, long-press it and turn it off.
- The setting is under Settings, Media controls. Both apps need a version that has this; an older RomCon on the PC is left alone until you update it and connect to it once from the app.
- With several paired PCs, the phone stays with one at a time: the most recently used one it can reach.

### Connection

- PCs on the same Wi-Fi show up automatically.
- Over Tailscale (or any routed network), add the PC by its 100.x address or MagicDNS name.
- If the phone is on the PC's Wi-Fi it uses the faster LAN path, also when it reconnects after a while in the background, and it follows the PC when the router gives it a new address.
- Pointer movement and scrolling go over UDP, which keeps the pointer smooth on weak Wi-Fi. Clicks, keys and text always use TCP. If UDP can't get through, the app carries on with TCP. To send everything over TCP, choose TCP in Settings, Connection.
- Reconnects automatically. When the app goes to the background it stops controlling the PC, and the PC releases any held keys or buttons. Only the connection for the lock screen media controls stays.
- A *Lock PC* button, off by default (Settings, General). Windows only lets you unlock at the PC itself.
- *Pause remote control* on the PC, and a notification when a phone connects.

### Themes

Both apps offer System default, Light, Dark and OLED black. On the PC, the theme is on the **Settings** tab.

## Managing phones

- **Pair another phone**: click **Pair a new phone** in the PC window or the tray menu. Pairing stays open for 3 minutes.
- **Revoke a phone**: click **Remove** next to it under *Paired phones*.
- **Stop all control for a while**: click **Pause remote control** in the PC window. Phones also drop their media controls until you resume.

## Updates

Both apps look for a newer release on this repository's [releases page](https://github.com/mikep49/romcon/releases) and install it for you. Your settings and paired phones carry over.

- **On the PC**, RomCon checks a few seconds after it starts, and once a day while it keeps running. When there's a new version, a notification says so. Click it, or open the **Settings** tab, and click **Update to …**. RomCon downloads the new `RomCon.exe`, puts it in place of the old one and restarts. **Check for updates** on the Settings tab checks again. If RomCon can't change the folder it's in (for example a folder under `C:\Program Files` while it runs without administrator rights), it offers to open the download page instead.
- **On the phone**, the app checks each time it opens. A new version shows a card on the home screen. Tap **Update**, or **Not now** to hide it until the app opens again. Settings, Updates, has the same and a **Check for updates** button. The app downloads the new APK and opens Android's installer on it. The first time, Android asks you to allow RomCon to install apps.
- [Obtainium](https://obtainium.imranr.dev/) works as well, if you'd rather it kept the phone app up to date.

## Tailscale

Install Tailscale on both devices and sign them in to the same tailnet. On the phone, add the PC by its Tailscale IP (`100.x.y.z`) or MagicDNS name. Nothing else is needed: Tailscale already encrypts the link, and RomCon adds its own TLS and pairing on top. Broadcast discovery doesn't cross Tailscale, which is why you add the PC by address.

If the phone can't reach the PC over Tailscale, check that Windows Firewall allows RomCon on the network profile Windows assigned to the Tailscale adapter.

## Security

- **Pairing is required.** A phone can only control the PC after you pair it with a PIN that's shown on the PC screen. The PIN works once and expires after 3 minutes. Pairing closes after 5 wrong attempts. Pairing is only open while you have it turned on.
- **Encrypted.** All TCP traffic is TLS 1.2, and pointer movement sent over UDP is AES-256-GCM with a key the PC issues over that TLS connection. The PC makes its own certificate on first run (stored DPAPI-encrypted in `%APPDATA%\RomCon`, or on Linux in `~/.config/romcon`, readable only by you). The phone pins that certificate when pairing and refuses any other, so a device impersonating the PC never sees your keystrokes. The matching *PC code* on both screens guards the first pairing.
- **Administrator rights.** With *Always run as administrator* and *Start with Windows* both on, RomCon gets full rights at every sign-in without a prompt. Keep `RomCon.exe` in a folder only administrators can change, such as one under `C:\Program Files`, so another program can't swap it out first.
- **UAC prompts and the lock screen.** With *Control UAC prompts and the lock screen* on, any paired phone can say Yes to administrator prompts and type your PIN or password on the lock screen. The service's helper only takes input from a program running as administrator in the same Windows session, and RomCon only sends input to a helper running as SYSTEM, so another program can't pose as it and read what you type. Turn the switch off to remove the service.
- **Virtual mouse and keyboard on Linux.** The udev rule that *Set up input* adds lets the person logged in at the screen make input devices. Any program running as that person can then do the same, much as any program can already send input on X11. Other users, and logins over SSH, don't get it. Turn off **Virtual mouse and keyboard** to take it away.
- **Revocable.** Each phone gets its own random token. The PC stores only a hash of it, and removing the phone on the PC revokes it at once. Tokens are kept in the app's private storage, excluded from Android backups, and encrypted with a key held by the Android Keystore (in secure hardware on most phones), so a copy of the app's files doesn't give them away.
- **Updates.** Both apps only ever ask GitHub about this repository's latest release, over HTTPS. A download whose SHA-256 doesn't match the one GitHub lists for that file is thrown away. Android also refuses an update that isn't signed with the same key as the installed app.

## Limitations

These are Windows rules, not bugs.

- **Lock screen and UAC prompts**: Windows shows these on its secure desktop, where only programs running as SYSTEM can send input. To control them from the phone, turn on **Control UAC prompts and the lock screen** on the Settings tab. RomCon then adds a small Windows service, *RomCon secure desktop helper*, with its own copy of RomCon in `C:\Program Files\RomCon`. This needs RomCon to run as administrator, so the switch also turns on **Always run as administrator**. Turning the switch off removes the service and that copy. It works while you're signed in and RomCon is running, including when the PC is locked. It doesn't work at the sign-in screen after a restart, before RomCon has started.
- **Answering UAC prompts from the phone**: with that switch on, a UAC prompt on the PC also shows up on the phone, with what the prompt says and *Yes* and *No* buttons. Tap one and RomCon presses it on the PC. A prompt that wants a password offers *Type password* instead of *Yes*: type it with the keyboard and press Enter. If you close the phone's dialog without answering, the prompt stays open on the PC, and you can still answer it with the trackpad. With the switch off, the phone tells you a prompt is open and how to answer it from the phone next time. Nothing shows while remote control is paused.
- **UAC prompts as notifications**: when RomCon isn't open on the phone, a prompt arrives as a notification with *Yes* and *No* buttons instead. It comes over the same background connection as the lock screen media controls, so it needs *Show on the lock screen* on (under Settings > Media controls, on by default), and it stops when that connection does, for example when the time limit in those settings runs out. On a locked phone, *Yes* asks you to unlock first, so someone who picks up your phone can't approve anything on the PC. Whether the lock screen shows what the prompt says follows Android's own setting for sensitive notification content. A prompt that wants a password asks you to open RomCon to type it. You can turn these notifications off in Android's settings for RomCon, under *UAC prompts*.
- **Ctrl+Alt+Del**: Windows only accepts it from the real keyboard.
- **Admin windows** (Task Manager, installers, admin terminals): Windows ignores input from a normal app aimed at an elevated window. To control those, turn on **Always run as administrator** on the Settings tab, or use **Restart as administrator** in the tray menu or window for just this once. With it always on, Windows asks for permission when you open RomCon. When RomCon starts with Windows, a scheduled task named *RomCon* starts it as administrator without asking.
- Some games read raw hardware input and may ignore injected mouse or keyboard events.

## Linux

The Linux app works like the Windows app. It has the same window with Home and Settings tabs, the same themes, and the same pairing, phone list, addresses, updates and activity log. It's one file, `RomCon-x86_64.AppImage`, for x86-64 PCs. It runs on X11 desktops, and on Wayland ones that have Xwayland, which GNOME, KDE Plasma and the other big desktops do. It brings everything it needs, so nothing else has to be installed.

### Running it

- Download it, keep it somewhere it can stay (such as `~/Applications`), and make it executable: `chmod +x RomCon-x86_64.AppImage`, or tick *Allow executing file as program* in its properties. Then open it.
- RomCon adds itself to the app menu with its icon. If you move or rename the AppImage, open it once from its new place, and the menu entry and *Start when I log in* follow it. To leave the menu alone, turn off **Show RomCon in the app menu** on the Settings tab.
- If it won't start and says FUSE is missing, install your distribution's `fuse3` package, or start it with `--appimage-extract-and-run`.
- Closing the window leaves RomCon running in the tray, where the desktop has one. Plain GNOME has no tray. Add the *AppIndicator and KStatusNotifierItem Support* extension (Ubuntu ships it turned on), and RomCon's icon shows in the top bar. Without a tray, open RomCon again from the app menu to bring its window back. The window then has an **Exit RomCon** button.
- **Start when I log in** adds `romcon.desktop` to `~/.config/autostart`. RomCon then starts in the background.
- Settings and paired phones are in `~/.config/romcon`, in the same format as on Windows. The PC's certificate is kept there in a file only you can read, like an SSH key.

### Input on Wayland

Wayland desktops don't take input from other apps, only from devices. So on Wayland, RomCon controls the PC through a virtual mouse and keyboard of its own, the way game controller drivers do. Making those needs access to `/dev/uinput`, which only root has to begin with.

The first time, RomCon's status says *Needs setup*. Click **Set up input** and enter your password when the desktop asks. RomCon adds a udev rule, `/etc/udev/rules.d/60-romcon-uinput.rules`, which gives `/dev/uinput` to whoever is logged in at the screen and nobody else. Steam's controller rules work the same way. It also has the `uinput` module load at startup, through `/etc/modules-load.d/romcon-uinput.conf`. Turning off **Virtual mouse and keyboard** on the Settings tab removes both. Without `pkexec`, RomCon shows the commands to run in a terminal instead.

On X11, RomCon types and moves the pointer through XTest and needs no setup. The switch is there if you'd rather use the virtual devices on X11 too.

The [Security](#security) section says what the rule allows.

### What's different from Windows

- **Shortcuts.** The phone's keys and shortcuts are Windows ones. With **Translate Windows shortcuts** on, RomCon does them this desktop's way:
  - Win+L locks the screen.
  - Win+Tab opens the overview.
  - Win+Shift+S takes a screenshot of an area.
  - Ctrl+Shift+Esc opens the system monitor.
  - Win+R opens the run dialog (KRunner on KDE).

  Shortcuts that are the same on Linux, like Ctrl+C or Alt+F4, go through as they are.
- **Typing** uses the keys of the PC's current keyboard layout. On X11, characters that layout doesn't have, such as emoji or another alphabet, work too. A virtual keyboard has only the layout's keys, so on Wayland those characters are left out.
- **Lock PC** asks the desktop to lock the screen through systemd-logind, or through its screen saver if that doesn't work.
- **Media controls** show what any player that supports MPRIS is playing, which covers browsers, Spotify, VLC and most others. That's the same list GNOME's and KDE's own media controls show. Volume is the default output's, read and set through PipeWire (`wpctl`) or PulseAudio (`pactl`). RomCon hears about volume changes through `pactl`, which works with both. Without it, RomCon checks what's playing every second while a phone shows media controls.
- **Desktop buttons** on the phone show the desktop's workspaces.
- **Notifications** use the desktop's own, when a phone connects or an update is ready.
- **Updates** download the new AppImage and put it in place of the old one, then restart RomCon. RomCon needs to be able to write to the folder the AppImage is in. If it can't, it offers to open the download page instead.
- **No UAC switch.** Linux has nothing like Windows' secure desktop, so the Settings tab has no *Control UAC prompts and the lock screen* or *Always run as administrator*, and the phone gets no UAC prompts.

### Firewall

Many desktop distributions leave the firewall off. Fedora and openSUSE turn on firewalld, and some people turn on ufw. If yours is on, open RomCon's ports:

```sh
# ufw
sudo ufw allow 50505/tcp
sudo ufw allow 50505:50506/udp

# firewalld
sudo firewall-cmd --permanent --add-port=50505/tcp --add-port=50505-50506/udp
sudo firewall-cmd --reload
```

UDP 50506 is only for finding the PC on the same Wi-Fi. Without it, add the PC by address. If RomCon moved to another port (the window shows which), open that one in place of 50505.

## Development

### Building

- **Windows app**: run `windows\build.ps1`. It compiles `windows\bin\RomCon.exe` against the .NET Framework 4.8 that comes with Windows, so it needs only a C# compiler: Visual Studio or its Build Tools with the C# workload, or the .NET SDK.
- **Linux app**: on an x86-64 Linux (WSL works), run `linux/build.sh`. It builds `linux/bin/RomCon-x86_64.AppImage` with the .NET 10 SDK (set `DOTNET` to its `dotnet` if that isn't on the `PATH`). The first time, it downloads `appimagetool` and the AppImage runtime into `linux/build`. The app is C# with Avalonia for the window. `dotnet build linux` also compiles it on Windows, to check for errors.
- **Both PC apps** compile in `shared/src`: the server, the protocol, pairing, settings and the updater. It has to stay C# that both .NET Framework 4.8 and .NET 10 take. What an app does its own way is in the files of its `src` folder named `…Platform.cs`.
- **Android app**: `cd android`, then `.\gradlew.bat assembleDebug`. It needs JDK 21 or newer (Android Studio's bundled one works) and the Android SDK. `assembleRelease` signs with the key described in `~/.romcon/keystore.properties` (`storeFile`, `storePassword`, `keyAlias`, `keyPassword`; `ROMCON_KEYSTORE_PROPERTIES` points elsewhere), or with the debug key if there's no such file.

### Releases

Tag a release `v<version>`, matching `versionName` in `android/app/build.gradle.kts` (raise `versionCode` too), the assembly version in `windows/src/Program.cs` and `<Version>` in `linux/RomCon.csproj`. Attach the three apps named exactly `RomCon.exe`, `RomCon-x86_64.AppImage` and `RomCon.apk`: the README's download links, Obtainium and the apps' own updaters all look for those names on the latest release. Every APK must be signed with the same key, or Android won't install it over the previous one.

### Ports

| Port | Use |
| --- | --- |
| TCP 50505 | Control connection |
| UDP 50505 | Pointer movement (without it, the phone uses TCP) |
| UDP 50506 | Discovery |

If Windows has reserved 50505 (it lends ports above 49152 to Hyper-V, WSL and Docker), RomCon moves to 45505, 46505 or 47505 and saves that as `port=` in `settings.ini`. Paired phones find it there by themselves. The Linux app does the same if another program has the port.

The wire format is in [protocol.md](protocol.md).

### Command-line flags

`RomCon.exe` and the Linux AppImage accept:

| Flag | Effect |
| --- | --- |
| `--dry-run` | Log input and media commands instead of carrying them out. Also logs the pairing PIN. What's playing is still read, so the phone's media controls can be tried. |
| `--data-dir <dir>` | Use another settings folder instead of `%APPDATA%\RomCon` (on Linux, `~/.config/romcon`). |
| `--port <n>` | Listen on another port, TCP and UDP (the permanent setting is `port=` in `settings.ini`). |
| `--minimized` | Start in the tray (used by *Start with Windows* and *Start when I log in*). |

On Linux, `--version` prints the version, and setting `ROMCON_INPUT` to `xtest` or `uinput` picks how input is sent, whatever the desktop.

### Tests

- **PC apps**: `dotnet test tests`. On Linux it tests the Linux app. The tests that type into a window need an X server and `setxkbmap`, and are skipped without a display; `xvfb-run -a dotnet test tests` runs them without disturbing your own. On Windows it tests `windows\bin\RomCon.exe`, so run `windows\build.ps1` first. The ones in `tests/shared` run on both.
- **Android app**: `./gradlew testDebugUnitTest lintDebug` in `android`.

GitHub runs all of these on every pull request and every push to `master` (`.github/workflows/ci.yml`).

### Testing against a real server

The Android unit tests include `LiveServerTest`, which pairs with and drives a real PC server through the app's own networking code. It's skipped unless you point it at one:

```powershell
RomCon.exe --dry-run --data-dir $env:TEMP\romcon-test --port 50599
# read the PIN from the RomCon window, then:
cd android
$env:ROMCON_TEST_HOST="127.0.0.1"; $env:ROMCON_TEST_PORT="50599"; $env:ROMCON_TEST_PIN="123456"
.\gradlew.bat testDebugUnitTest
```

On Linux, `tests/live.sh <RomCon>` does all that by itself, given the published program or the AppImage. From Windows, the same works against the Linux app run with the same flags: in WSL, use the WSL address (`hostname -I`) as `ROMCON_TEST_HOST`, so UDP reaches it too.
