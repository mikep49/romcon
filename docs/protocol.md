# RomCon protocol, version 1

The apps implement this in `windows/src/Protocol.cs` and `android/app/src/main/java/dev/romcon/net/Protocol.kt`. The Linux app compiles in the Windows app's `Protocol.cs`, so the two PC apps share one copy. The Linux app takes the same Windows key codes and wheel units, and turns them into Linux ones itself. It also leaves out the UAC messages, since it never has a prompt to report.

## Discovery (UDP 50506)

The phone broadcasts the ASCII string `ROMCON?1` to `255.255.255.255:50506` and to each interface's directed broadcast address. Each PC answers by unicast with four `\n`-separated lines:

```
ROMCON!1
<PC name>
<TCP port>
<SHA-256 of the PC's certificate, 64 lowercase hex chars>
```

## Control connection (TCP 50505, TLS)

When the PC can't listen on its port (Windows reserves random blocks of ports above 49152 for Hyper-V, WSL and Docker, and one can cover 50505), it tries 45505, 46505 and 47505 in that order and keeps the first that works. A phone that can't reach a paired PC on its saved port tries those same ports, still pinning the PC's certificate, and saves the one that answers.

The phone opens TCP, then TLS 1.2. The PC presents a self-signed RSA-2048 certificate. The phone doesn't validate it against any CA. Instead it compares the certificate's SHA-256 with the fingerprint it pinned at pairing, and refuses any other. The 8-character *PC code* shown while pairing is the first 8 hex digits of that fingerprint, uppercased and split 4+4.

### Frames

Every message in both directions is

```
u16 length   (big-endian; counts the type byte plus payload; 1..8192)
u8  type
... payload
```

Integers are big-endian. `str` is `u16 byte length` followed by UTF-8 bytes. `i16` is a two's-complement `u16`.

### Sign-in

The phone's first frame must be **HELLO**. The PC waits up to 120 s for it.

| Type | Name | Payload |
| --- | --- | --- |
| `0x01` | HELLO | `u8 version (1)`, `str deviceId`, `str deviceName`, `u8 mode` (0 = token, 1 = PIN), `str secret`, then optionally `u8 role` (0 = control, 1 = media link) |
| `0x81` | WELCOME | `str pcName`, `str token`, then optionally `u8 features` (bit 0: the PC offers media links; bit 1: it shares its clipboard). The token is non-empty only after PIN pairing; the phone stores it. |
| `0x82` | REJECTED | `u8 code`, `str message`, then the PC closes the connection |

Rejection codes: 1 version mismatch, 2 not paired (unknown device or token), 3 wrong PIN, 4 pairing not open, 5 too many wrong PINs (pairing closed).

A PIN is accepted only while pairing is open on the PC (3 minutes, single use, closed after 5 failures). The PC stores the SHA-256 of each issued token, never the token.

`role` and `features` were added after the first release. A receiver reads them only if the frame has bytes left, so an app that predates them simply sends a shorter frame, and one that doesn't know them ignores the extra byte. A missing role means control. A role of media is honoured only with a token; a phone pairing with a PIN gets a control connection.

### After WELCOME

Phone to PC:

| Type | Name | Payload |
| --- | --- | --- |
| `0x02` | PING | none. The PC answers PONG. The phone pings every 2.5 s; the PC drops a link that's silent for 20 s. |
| `0x03` | UDP_REQUEST | none. The phone wants to send pointer movement over UDP. The PC answers UDP_OFFER. |
| `0x04` | UDP_SYNC | `u64 counter`: see *Pointer movement over UDP* |
| `0x10` | MOUSE_MOVE | `i16 dx`, `i16 dy`: relative pixels |
| `0x11` | MOUSE_BUTTON | `u8 button` (0 left, 1 right, 2 middle, 3 back, 4 forward), `u8 down` (1/0) |
| `0x12` | SCROLL | `i16 vertical`, `i16 horizontal`: Windows wheel units, 120 per notch. Positive is up / right. |
| `0x20` | TEXT | `str text`: typed as Unicode; `\n` is Enter, `\t` Tab, `\b` Backspace |
| `0x21` | KEY | `u16 virtualKey` (Windows VK code), `u8 action` (0 up, 1 down, 2 tap), `u8 mods` (tap only) |
| `0x22` | CHAR_WITH_MODS | `u8 mods`, `u16 utf16char`: the PC finds the key for the character on its current layout and taps it with the modifiers |
| `0x23` | CLIPBOARD_SET | A piece of text for the PC's clipboard: see *Clipboard* |
| `0x24` | CLIPBOARD_GET | none. The PC answers CLIPBOARD: see *Clipboard* |
| `0x30` | COMMAND | `u8 command` (1 = lock the workstation) |
| `0x31` | SWITCH_DESKTOP | `u8 index`: show that virtual desktop, 0 being the first |
| `0x32` | UAC_ANSWER | `u32 id`, `u8 allow` (1 Yes, 0 No): see *UAC prompts* |
| `0x40` | MEDIA_COMMAND | `u8 command`, `u32 value`: see *Media link* |

`mods` bits: 1 Ctrl, 2 Alt, 4 Shift, 8 Win.

PC to phone:

| Type | Name | Payload |
| --- | --- | --- |
| `0x83` | PONG | none |
| `0x84` | STATUS | `u8 paused`. Sent after WELCOME and whenever remote control is paused or resumed on the PC. |
| `0x85` | UDP_OFFER | `u16 udpPort`, `u32 channelId`, 32 bytes of key |
| `0x86` | UDP_PONG | none. The PC received a PING by UDP. |
| `0x87` | MEDIA | What's playing: see *Media link* |
| `0x88` | MEDIA_ART | A piece of the artwork: see *Media link* |
| `0x89` | DESKTOPS | `u8 count`, `u8 current` (0 is the first). The PC's virtual desktops, sent after STATUS and whenever one is added, removed or shown. A PC that predates it never sends it, and the phone takes that as one desktop. |
| `0x8A` | UAC | `u32 id`, `u8 state`, `str text`: see *UAC prompts* |
| `0x8B` | CLIPBOARD | The text on the PC's clipboard, or why there's none: see *Clipboard* |
| `0x8C` | CLIPBOARD_STORED | `u8 result`: how a CLIPBOARD_SET went. See *Clipboard* |

Receivers ignore frame types they don't know, so either side can add messages without breaking the other.

The PC reads its desktops from where Explorer keeps them in the registry and switches with Ctrl+Win+Left and Right, one desktop at a time, waiting for each before the next. While it's on its way it sends no DESKTOPS; once it gets there, or can't go any further, it sends one, even if nothing changed, so the phone that asked shows where the PC really is.

The PC tracks buttons and keys each phone holds down (MOUSE_BUTTON, KEY down/up) and releases them when the connection ends.

The trackpad's multi-finger gestures need nothing of their own. Pinch to zoom is KEY down Ctrl, a SCROLL of whole notches (±120) for each step, then KEY up Ctrl. Switching apps is KEY down Alt, a KEY tap of Tab (with Shift to go back) for each step, then KEY up Alt when the fingers lift. Task View and Show desktop are KEY taps of Tab and D with Win, and switching desktops is SWITCH_DESKTOP. A SCROLL that travels by UDP still lands while Ctrl is down, since the PC holds datagrams back until it has the TCP frames sent before them, and the UDP_SYNC sent before KEY up lets it apply the last one first.

## Clipboard

The phone can put text on the PC's clipboard and copy the text on it. It only does so with a PC whose WELCOME has the clipboard feature bit, since an older one would never answer. Both go over a control connection; a media link ignores them.

Text travels as UTF-8 with `\n` line ends, in pieces, since it may be longer than a frame:

```
u16 index        0, 1, 2, ...
u16 count        how many pieces the text takes; an empty text is one empty piece
...              up to 8000 bytes of the text. A piece may end partway through a character.
```

A text is at most 1 MiB (1,048,576 bytes) of UTF-8.

**Phone to PC.** CLIPBOARD_SET is one such piece. Once the PC has the last piece it puts the text on its clipboard (an empty text clears it) and answers CLIPBOARD_STORED. Piece 0 starts a new text; a piece out of turn drops the text it belongs to, and gets no answer. The PC handles the text before the frame that follows it, so a Ctrl+V sent straight after pastes it.

**PC to phone.** CLIPBOARD_GET asks for the text on the PC's clipboard. The PC answers with CLIPBOARD frames, each one `u8 result` followed by a piece. For any result but 0 there's a single empty piece (0 of 1).

| Result | |
| --- | --- |
| 0 | Done. For CLIPBOARD, the text follows. |
| 1 | The clipboard holds no text: it's empty, or has a picture or files. |
| 2 | The PC couldn't open the clipboard, usually because another program kept it open. |
| 3 | The text is over 1 MiB. |
| 4 | Remote control is paused on the PC, so it did nothing. |

A Windows PC turns `\n` into `\r\n` when it sets its clipboard and back when it reads it. A Linux PC uses the X11 clipboard, which on Wayland is Xwayland's: the compositor keeps that in step with the Wayland clipboard. The PC logs each time a phone sets or reads its clipboard, but not the text.

## UAC prompts

While a phone is connected, the PC watches for UAC prompts (a `consent.exe` in the signed-in user's session). It sends UAC to every control connection after DESKTOPS, and to every media link after its first MEDIA, then again whenever a prompt opens, changes or closes. The phone shows the prompt as a dialog while the app is open and connected to that PC, and otherwise as a notification from its media link:

| State | | `text` |
| --- | --- | --- |
| 0 | No prompt (any shown can go) | empty |
| 1 | A prompt the phone can answer Yes or No | what the prompt says, one line each |
| 2 | Like 1, but the prompt wants a password, typed with TEXT and KEY | what the prompt says |
| 3 | A prompt the phone can't answer | why, for the phone to show |

Each prompt the PC shows gets a new `id`. UAC_ANSWER quotes it, and the PC ignores an answer whose `id` isn't the prompt it's showing, so a late answer can't land on a later prompt. The PC doesn't reply; the prompt closing arrives as UAC with state 0. If it couldn't press the button, it sends the prompt again under a new `id` with state 3. Nothing is shown (state 0) while remote control is paused.

A media link stays up all day, so the PC doesn't list processes twice a second just in case. It does that only while the secure desktop has the input (which RomCon notices cheaply: it can't open the input desktop then), while a prompt is up, and otherwise every 2 seconds, for PCs set to show prompts on the normal desktop.

Only the helper behind *Control UAC prompts and the lock screen* can read the prompt and press its buttons, since it runs as SYSTEM and the prompt is on the secure desktop. For each question, the helper starts a short-lived copy of RomCon (`--uac-probe`) on that desktop, which finds the prompt through UI Automation. Yes and No are the two buttons in the prompt's bottom row, Yes first in reading order. They're found by position rather than by name, because the names depend on the language. Without the helper, the PC sends state 3.

## Media link

A second kind of connection, which the phone keeps open in the background to show the PC's media controls on its lock screen. It's the same TLS connection and sign-in, with `role` 1 in HELLO. The phone only opens one to a PC whose WELCOME had the media feature bit.

On a media link the PC accepts PING, MEDIA_COMMAND and UAC_ANSWER and ignores everything else, so the link can't move the pointer or type. UAC_ANSWER comes from the buttons on the phone's notification, and the phone only sends Yes once it's unlocked. It doesn't count as a connected phone on the PC, and the PC doesn't drop it for being silent: a sleeping phone stops pinging, and TCP keep-alive (every 5 minutes) finds dead links instead. A phone has one media link per PC; a new one replaces the old.

The PC sends MEDIA right after WELCOME and again whenever something in it changes:

```
u8  state        0 nothing to show, 1 playing, 2 paused
u8  can          bits: 1 play, 2 pause, 4 next, 8 previous, 16 seek, 32 volume
u8  volume       the PC's master volume, 0..100
u8  muted
u32 positionMs   where playback is as the frame is sent
u32 durationMs   0 if unknown (a live stream)
u16 ratePercent  playback speed; 100 is normal
u32 artId        0 for no artwork
str title
str artist
```

The phone moves the position on by itself from `positionMs` at `ratePercent`, so the PC sends a new MEDIA for a position only when it jumps. A paused player is reported for 10 minutes after it was last playing, then as state 0. While remote control is paused on the PC, and as the PC goes to sleep, the state is 0.

The PC doesn't poll for any of this while a media link is up. Windows' media sessions and Linux's MPRIS players say when their track, state or position changes, and so do Windows' audio service and the Linux sound server (through `pactl subscribe`) for the volume. The PC then reads everything once, about 100 ms after the first change of a burst. On top of that it looks every second for 6 seconds after a new track (players often add the artwork late), every 200 ms for 1.5 seconds after a media command, and every 30 seconds in case a player changed without saying so. Whatever it can't listen to, such as the volume on a Linux PC without `pactl`, it checks every second, as before.

A non-zero `artId` names a JPEG (at most 480 pixels a side) that follows in MEDIA_ART frames, unless this connection has already been sent that id:

```
u32 artId
u16 index        0, 1, 2, ...
u16 count        how many frames the picture takes
...              up to 8000 bytes of the JPEG
```

MEDIA_COMMAND, phone to PC, is `u8 command`, `u32 value`:

| Command | | Value |
| --- | --- | --- |
| 1 | Play | unused |
| 2 | Pause | unused |
| 3 | Next | unused |
| 4 | Previous | unused |
| 5 | Seek | position in milliseconds |
| 6 | Set volume | 0..100 |
| 7 | Adjust volume | change in percent, a two's-complement `i32`. Turning a muted PC up unmutes it from 0; turning it down leaves it muted. The PC may round the change to its own volume steps. |

Playback commands go to the player the last MEDIA described. The PC doesn't answer a command; the result arrives as the next MEDIA.

## Pointer movement over UDP (UDP 50505)

On by default, and can be turned off on the phone (Settings, Connection). MOUSE_MOVE and SCROLL can travel as UDP datagrams, so a packet the network drops costs one movement instead of stalling the pointer while TCP resends. Sign-in and every other message stay on the TLS connection, which also carries the key. The UDP port has the same number as the TCP port.

1. After WELCOME the phone sends UDP_REQUEST. A PC without UDP support ignores it, and the phone carries on with TCP.
2. The PC answers UDP_OFFER with a random channel id and a random 256-bit key, both good for this connection only.
3. The phone sends datagrams to `udpPort` at the PC's address. The PC never sends datagrams.

A datagram is

```
u32 channelId
u64 counter      (1, 2, 3, ... per channel; never reused)
...              AES-256-GCM ciphertext
16 bytes         GCM tag
```

The first 12 bytes are the GCM nonce; there is no additional authenticated data. The plaintext is `u32 tcpFrames` followed by one or more frames in the TCP framing. Only PING, MOUSE_MOVE and SCROLL are accepted. The PC drops a datagram whose tag doesn't verify or whose counter it has already accepted; counters may arrive out of order within a window of 64.

**Knowing it works.** The PC answers a PING that came by UDP with UDP_PONG over TCP. The phone probes with a PING twice on receiving the offer and then every 2.5 s. It sends movement by UDP only while the last UDP_PONG is under 7.5 s old, and over TCP otherwise, so a network that blocks UDP just means TCP.

**Keeping the order.** A movement and a click sent one after the other take different roads, and either can arrive first.

- `tcpFrames` is how many frames the phone had written to the TCP connection after HELLO when it sent the datagram. The PC counts the frames it has handled the same way and holds a datagram's movement until it has caught up, so movement never overtakes an earlier click or key.
- Before a TCP frame other than PING that follows datagrams, the phone sends UDP_SYNC with the counter of the last datagram. The PC then waits up to 40 ms for that datagram, or a later one, before going on to the next frame. A datagram that hasn't come by then counts as lost.
