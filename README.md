# KeyBuddy

A tiny hand-drawn avatar that lives in the bottom-right corner of your screen, right above the taskbar. When you type, he smacks the keyboard with his hands and the keys you press pop up over his head, then disappear.

Windows only. One small `.exe`, no install, no dependencies.

## Features

- Always on top, never steals focus. The empty area around him lets clicks pass through to the windows below; only his drawn pixels catch clicks
- Hands hit the keyboard: left hand for left keys, right hand for right keys, both for Space
- Pressed keys appear as little key caps (`Ctrl+Shift+S` shows as one cap) and fade away
- Silly mode:
  - Enter: he jumps and all the keys fly away
  - Backspace: he shakes his head and eats the last key
  - Typing fast: sweat drops and speed lines
  - Idle for a while: he falls asleep (`z z z`), and wakes up when you press a key
  - Poke him with a click, poke 4 times fast and he gets mad
- Drag him anywhere you like
- Tray icon and settings window
- Optional start with Windows

## Use

1. Download `KeyBuddy.exe`
2. Run it
3. Type something

That is it. To close him, right-click him (or the tray icon) and pick **Exit**.

### Controls

| Action | What happens |
|---|---|
| Left click | Poke him |
| Drag | Move him |
| Double click | Open settings |
| Right click | Menu (settings, hide keys, silly mode, size, change avatar, rig avatar, exit) |

### Settings

Double-click him or the tray icon.

| Setting | Meaning |
|---|---|
| Size | Tiny, Small, Medium, Large, Huge. Default is picked from your Windows scale |
| Avatar | **Change...** to use your own picture, **Rig...** to mark its hands and eyes, **Default** to go back |
| Show keys | Turn key caps on or off |
| Key stays (sec) | How long a key cap stays on screen |
| Max keys | How many key caps can show at once |
| Silly mode | Extra animations |
| Fall asleep / Sleep after | Sleep when idle |
| Start with Windows | Run on login |

Settings are saved per computer in `%APPDATA%\KeyBuddy\settings.ini`.

> **Heads up:** KeyBuddy shows what you type. Use **Hide keys** from the right-click menu before typing passwords, especially if you stream or share your screen.

## Use your own drawing

Open settings → **Avatar → Change...** (or right-click → **Change avatar...**) and pick any picture: PNG, JPG, BMP, GIF, TIFF or ICO, any size. The swap is instant, nothing to restart.

KeyBuddy then:

- finds the drawing (transparent PNG: the visible pixels; anything else: everything that differs from the background color at the edges)
- crops away the empty space
- scales it to buddy size: big pictures are smoothed down, tiny pixel art is blown up with sharp pixels
- fills closed shapes and adds a thin sticker edge in the background color

The result is saved to `%APPDATA%\KeyBuddy\avatar.png`. **Default** deletes it and brings the original buddy back.

Tips: a drawing on a plain background works best. Lines with big gaps will not get filled inside. A photo works too, but it shows up as a plain rectangle.

### Rig it (hands, eyes, neck)

Right after you pick a picture, the **Rig your buddy** window opens. Later you can open it again with settings → **Avatar → Rig...** or right-click → **Rig avatar (hands, eyes)...**.

Mark the parts on your picture, one step at a time:

| Mark | How | What it does |
|---|---|---|
| Left hand / Right hand | drag a box | smacks down when you type keys on that side |
| Left eye / Right eye | drag a tight box | blinks, squints when poked or dragged, closes when asleep |
| Neck | click a line | everything above it bobs and squashes, everything below stays put |

Skip anything your drawing doesn't have. Drag again to redo a mark, or use **Clear this** / **Clear all**. **Done** applies it right away. **Cancel** keeps the old marks.

Blinking eyes are covered with the most common color around the eye box, and the closed eye is drawn in the darkest color inside it, so the box should hug the eye.

Without a rig, a custom avatar still gets the key caps, jumps, shakes, squash-and-stretch and sleep. The whole drawing just moves as one piece.

The marks are saved to `%APPDATA%\KeyBuddy\rig.ini`. Picking a new picture or going back to **Default** deletes them.

## Build from source

You need the .NET Framework compiler that ships with Windows, nothing else.

```powershell
.\build.cmd
```

This compiles `KeyBuddy.cs` into `KeyBuddy.exe` with `avatar.png` and `KeyBuddy.ico` baked in.

To rebuild the icon from the avatar:

```powershell
.\KeyBuddy.exe --icon KeyBuddy.ico
.\build.cmd
```

To render a single test frame to a PNG (no window):

```powershell
.\KeyBuddy.exe --shot test.png                 # built-in avatar, 2x
.\KeyBuddy.exe --shot test.png my.jpg 1        # any picture, size 1x
.\KeyBuddy.exe --shot test.png - 0.5           # built-in avatar, Tiny
.\KeyBuddy.exe --shot test.png my.png 2 rig.ini pose   # with a rig, eyes shut, hands down
.\KeyBuddy.exe --rigshot test.png my.png rig.ini       # picture of the rig window
```

## How it works

- A global low-level keyboard hook (`WH_KEYBOARD_LL`) sees key presses. It only reads which key went down, nothing is saved or sent anywhere.
- The window is a layered, topmost, no-focus window drawn with `UpdateLayeredWindow`, so the pixels are crisp with real transparency.
- At Medium and up the drawing is pixel-scaled with nearest-neighbor, so it stays blocky and sharp. Tiny and Small are smoothed instead, so thin lines do not vanish.
- When nothing is happening, it stops redrawing and uses almost no CPU.

## Known limits

- Windows will not let a normal program see keys typed into an app running as administrator. To show those too, run KeyBuddy as administrator.
- He sits on the primary monitor only.
- Key labels follow the keyboard layout of the window you are typing in.

## Privacy

KeyBuddy does not save your keystrokes and does not use the network. It writes only its settings file and your custom avatar and its rig marks (if you pick one), plus one registry entry if you turn on "Start with Windows".

## License

[MIT](LICENSE)
