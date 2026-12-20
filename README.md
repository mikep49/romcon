# RomCon

Use your Android phone as a wireless trackpad and keyboard for a Windows or Linux PC. It works over your Wi-Fi, or from anywhere over Tailscale.

RomCon is an app for the PC and one for the phone:

- **The Windows app** sits in the tray and turns what the phone sends into mouse and keyboard input. It's a single exe of about 220 KB with no installer. It runs on Windows 10 and 11 as they come.
- **The Linux app** is its twin, with the same window and settings, and the same features wherever Linux has them. It's a single AppImage for x86-64 desktops, X11 or Wayland, with nothing to install.
- **The Android app** is the remote: a trackpad, your phone keyboard, and buttons for shortcuts and media keys. It needs Android 8.0 or newer.

<p align="center">
  <img src="docs/images/phone-trackpad.png" width="250" alt="The phone app connected to a PC: a trackpad with a scroll bar, and Keyboard, Windows, Shortcuts and a custom Launcher button below">
  &nbsp;
  <img src="docs/images/phone-shortcuts.png" width="250" alt="The phone app with the Shortcuts panel open: Ctrl, Alt, Shift and Win keys, and buttons such as Launcher, Switch app, Copy and Paste">
  &nbsp;
  <img src="docs/images/phone-lock-screen.jpg" width="250" alt="The phone's lock screen showing what the PC is playing, with its artwork, a pause button, a seek bar and the PC's volume">
</p>
<p align="center"><em>The phone app: the trackpad, the shortcuts panel, and the PC's media controls on the lock screen.</em></p>

<p align="center">
  <img src="docs/images/windows-app.png" width="720" alt="The RomCon window on the PC, showing a paired phone and the addresses a phone can connect to">
</p>
<p align="center"><em>The Windows app.</em></p>

## What it does

- **Trackpad.** Move, tap to click, two-finger scroll, double-tap and drag, pinch to zoom, and three- and four-finger swipes for Task View, the desktop and switching apps or desktops, like a precision touchpad, with clicks you can feel.
- **Keyboard.** The phone keyboard types straight into the PC, in any language, emoji included. There are Ctrl, Alt, Shift and Win keys, arrows, F-keys and common shortcuts.
- **Clipboard.** Put text from the phone on the PC's clipboard, or copy the PC's clipboard to the phone.
- **Media and system.** Play/pause, volume, switch app, show desktop and lock the PC.
- **Media controls on the lock screen.** While the PC is playing something, the phone shows what it is, with play/pause, 10-second back and forward buttons where supported, and the PC's volume, without unlocking it or opening the app.
- **A bar you choose.** Put up to five buttons you use most under the trackpad, and up to fifteen more in a folder that opens above it. They can include your own: pick the hotkey a button presses (Alt+Space for your launcher, say), or a few in a row with a wait between them, and give it an icon or a picture.
- **Finds your PC.** A PC on the same Wi-Fi shows up by itself. Over Tailscale, add it by address.
- **Private.** A phone has to be paired with a PIN shown on the PC, and everything it sends is encrypted.
- **Keeps itself up to date.** Both apps tell you when a new version is out and install it for you.

The [guide](docs/guide.md#features) lists every gesture, key and setting.

## Getting started

### 1. Get the two apps

**On a Windows PC**, download [RomCon.exe](https://github.com/mikep49/romcon/releases/latest/download/RomCon.exe) and put it anywhere you like. There's nothing to install.

**On a Linux PC**, download [RomCon-x86_64.AppImage](https://github.com/mikep49/romcon/releases/latest/download/RomCon-x86_64.AppImage), put it somewhere it can stay (such as `~/Applications`), and make it executable: run `chmod +x RomCon-x86_64.AppImage`, or tick *Allow executing file as program* in its properties. The guide has [more about Linux](docs/guide.md#linux).

**On the phone**, add RomCon to [Obtainium](https://obtainium.imranr.dev/), which also keeps it up to date:

<a href="https://apps.obtainium.imranr.dev/redirect?r=obtainium://add/https://github.com/mikep49/romcon"><img src="https://raw.githubusercontent.com/ImranR98/Obtainium/main/assets/graphics/badge_obtainium.png" height="56" alt="Get it on Obtainium"></a>

Or download [RomCon.apk](https://github.com/mikep49/romcon/releases/latest/download/RomCon.apk) and open it on the phone. Android asks you to allow installing from your browser or file manager the first time.

Every version is on the [releases page](https://github.com/mikep49/romcon/releases). After that, both apps check for new versions themselves and offer to [update](docs/guide.md#updates).

### 2. Pair your phone

1. **Run RomCon on the PC.** The first time, it opens its window and starts pairing. When Windows Firewall asks, allow RomCon on **private** networks. On Linux, if a firewall is on, [open RomCon's ports](docs/guide.md#firewall).
2. **Open the app on the phone.** On the same Wi-Fi, the PC appears under *On this Wi-Fi*. Otherwise tap **Add by address** and enter one of the addresses shown in the PC window.
3. **Pair.** Check that the *PC code* matches on both screens, then type the 6-digit PIN shown on the PC.

You pair once per phone. After that, tap the PC in the app to connect.

Closing the PC window leaves RomCon running in the tray. Turn on **Start with Windows** on its Settings tab to have it ready after every sign-in. On Linux, the switch is **Start when I log in**.

## Good to know

Windows itself blocks a few things:

- **Lock screen and UAC prompts.** To unlock the PC or click *Yes* on a UAC prompt from the phone, turn on **Control UAC prompts and the lock screen** on RomCon's Settings tab. It adds a small Windows service, and turning it off removes it again. With it on, a UAC prompt also pops up on the phone with *Yes* and *No* buttons, so you don't have to find them with the pointer: in the app if it's open, or as a notification if it isn't. Without it, you can lock the PC from the phone, but you unlock it at the PC.
- **Administrator windows**, such as Task Manager and installers. To control these, turn on **Always run as administrator** on RomCon's Settings tab, or choose **Restart as administrator** in its tray menu for just this once.
- **Some games** read the hardware directly and ignore RomCon's input.

On Linux:

- **Wayland** only takes input from devices, so RomCon adds a virtual mouse and keyboard. The first time, click **Set up input** in its window and enter your password. X11 needs no setup.
- **GNOME** shows no tray icons unless you add the *AppIndicator and KStatusNotifierItem Support* extension (Ubuntu has it already). Without a tray, RomCon keeps running after you close its window. Open it again from the app menu.

## More

- [Guide](docs/guide.md): all features, updates, Tailscale, security, Linux, and notes for developers.
- [Protocol](docs/protocol.md): how the two apps talk to each other.

## License

RomCon is free software, released under the [GNU General Public License v3.0 or later](LICENSE).
