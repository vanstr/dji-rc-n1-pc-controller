# dji-rc — DJI RC-N1 as a PC game controller

A small user-mode driver for the DJI RC-N1 remote (the controller of the Mini 2,
Air 2/2S, Mavic 3). It reads the sticks, gimbal wheel, buttons and mode switch
over USB and sends them to Windows as key presses, mouse movement, or a virtual
Xbox 360 pad. Each position of the mode switch can have its own mapping.

![The remap window](docs/remap-window.png)

Checked on a real RC-N1 with Windows 11. It needs no DJI software and, for
keys and mouse, no driver installation.

**Requirements:** Windows 10 or 11 (64-bit). Nothing else: the .NET Framework
the program and its build use is part of Windows.

This is a hobby project. It only reads from the controller and switches it to
simulator mode, which a power cycle undoes; it never sends pairing,
calibration or firmware commands. Use it at your own risk.

## Quick start

1. Plug a **data** USB-C cable into the port on the **bottom** edge of the
   controller (between the stick holders). The top port is only for the phone.
2. Switch the controller on. The drone can stay off.
3. Build the program once: `.\build.cmd`
4. Pick a mapping: `.\dji-rc.exe preset keyboard`
5. Open the remap window with `dji-rc-ui.exe` (or `dji-rc-ui.cmd`), press **Start driver**, and play.
   Or run `.\dji-rc.exe` in a terminal and stop it with Ctrl+C.

Keys and clicks go to whatever window has the focus, exactly as if you typed
them. The default keyboard mapping sends Esc from the pause button.

## The remap window

`dji-rc-ui.exe` (or `dji-rc ui`) shows the controller with a label beside
each control. Labels and parts light up as you use them, and each label shows
what the control does.

The UI executable opens without a console and accepts UI arguments directly,
for example `dji-rc-ui.exe cine --port COM3`.

- Click a part, its label, or a row on the right, then pick or type a target.
  A wrong target gets a warning mark with the reason.
- The tabs choose the layer: **All modes**, or one position of the mode switch.
  A dot marks the mode the switch is in now, and a number shows how many
  targets that mode replaces. Clicking C, N or S in the picture opens that tab.
- In a mode tab, grey values come from All modes. Typing a target replaces it
  for that mode only; the **×** button removes it again. Replaced targets are
  shown in blue in the picture.
- **Show the mode the switch is in** makes the tabs follow the controller.
- **Sensitivity** sets the dead zone, the mouse speed and the mouse curve.
- **Start driver** makes the window send to Windows. Editing is locked while
  it runs, so that the driver cannot type into the boxes.
- **Save** (Ctrl+S) writes `dji-rc.ini`. Changes apply at once, also before saving.

## Commands

| Command | What it does |
|---|---|
| `dji-rc` | Runs the driver until Ctrl+C. |
| `dji-rc ui` | Opens the remap window. `dji-rc ui cine` opens it on a mode. |
| `dji-rc preset keyboard` | Replaces the mapping with the keyboard-and-mouse one (`preset gamepad` for the pad). The old file is kept as `dji-rc.ini.bak`. |
| `dji-rc learn` | Finds a button by having you press it, then asks what it should do. For controllers that report buttons elsewhere. |
| `dji-rc check` | Waits for you to move one control, reports what it is mapped to, exits. |
| `dji-rc monitor` | Live sticks and raw data. Bytes that change are highlighted. |
| `dji-rc ports` | Lists DJI devices and whether the gamepad driver is installed. |
| `dji-rc selftest` | Runs the built-in tests. Needs no controller. |

`dji-rc --help` lists the options.

## Mapping file

`dji-rc.ini` sits next to the program. It is created on first start and can be
edited by hand.

```ini
[settings]
deadzone = 0.03          ; part of the stick travel around the centre that counts as zero
mouse_speed = 12         ; pixels per poll at full deflection
mouse_curve = 1.6        ; 1 = linear, higher = finer control near the centre

[axes]                   ; name = where it is read -> what it does
left_y  = 06/01 @8  -> key.S|key.W
right_x = 06/01 @2  -> mouse.x

[buttons]
shutter = 06/27 @18 &0x40 =0x40 -> mouse.left

[modes]                  ; switch positions that select a layer
cine = 06/27 @17 &0x30 =0x20

[mode.cine]              ; replaces single targets while the switch is in Cine
left_y = key.2|key.1
left_x = key.3|key.4
```

Targets:

- `key.W`, `key.SPACE`, `key.F5`, `key.SHIFT`, arrows, and so on
- `mouse.left`, `mouse.right`, `mouse.middle`; `mouse.x` and `mouse.y` for a stick
- `pad.A B X Y LB RB LT RT BACK START LS RS UP DOWN LEFT RIGHT GUIDE`
- `pad.LX LY RX RY` for sticks; put `-` in front to invert
- an axis can drive two targets, `negative|positive`: `key.A|key.D`. The key
  goes down when the stick passes half of its travel.
- a button target can start with `tap:` to press briefly when the control
  becomes active, in place of holding. This suits the mode switch: `tap:key.1`
- `none`

A button line reads: in frame `06/27`, payload byte 18, masked with `0x40`,
equals `0x40`. [docs/PROTOCOL.md](docs/PROTOCOL.md) lists where every control
of the RC-N1 is reported.

### The two presets

| Control | `preset keyboard` | `preset gamepad` |
|---|---|---|
| Right stick | Mouse | Right thumbstick |
| Left stick | W A S D (1 2 3 4 in Cine) | Left thumbstick |
| Gimbal wheel | Q / E | Left / right trigger |
| Shutter | Left mouse button | A |
| Fn | Right mouse button | B |
| Photo/video | Space | X |
| Pause / RTH | Esc | Start |
| Mode switch | Selects the layer | Cine = LB, Sport = RB, and selects the layer |

## Gamepad output

The virtual Xbox 360 pad needs the **ViGEmBus** bus driver
(<https://github.com/nefarius/ViGEmBus/releases>). `dji-rc` talks to the bus
directly, so nothing else has to be installed. This path is written against
the published interface but has not been run on a machine with ViGEmBus yet.

## Building and testing

```
.\build.cmd          build dji-rc.exe and dji-rc-ui.exe
.\build.cmd test     build, then run the tests
```

The build uses the C# 5 compiler that ships with Windows
(`%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe`), so no SDK is needed.
That is also why the code avoids newer C# syntax. Warnings are errors.

Every push is built and tested by GitHub Actions
(`.github/workflows/build.yml`).

`dji-rc selftest` covers the frame format and both checksums, the stream
parser, the mapping file, both presets, mode layers, tap targets and real key
and mouse output. The output test presses F13 and nudges the pointer by three
pixels; it is skipped when the screen is locked and on a build server.

## Layout

| Path | Contents |
|---|---|
| `src/Duml.cs` | DUML frame format, checksums, stream parser |
| `src/RcLink.cs`, `src/Poller.cs` | Serial link, port discovery, latest payload per frame type |
| `src/Controller.cs` | Finding the port that answers; probing for frame types |
| `src/Config.cs`, `src/Targets.cs` | The mapping file and the target names |
| `src/Mapper.cs` | Payloads in, keys / mouse / pad state out; mode layers |
| `src/DriverSession.cs` | The driver loop, shared by the command line and the window |
| `src/InputSender.cs`, `src/ViGEmPad.cs` | Output: SendInput, and the virtual pad |
| `src/Commands/` | One file per command, and the built-in tests |
| `src/Gui/` | The remap window and the controller drawing |
| `docs/PROTOCOL.md` | What the controller sends, as measured |

## Troubleshooting

- **"no DJI controller found"**: the cable is in the top port, is charge-only,
  or the controller is off. `dji-rc ports` shows what Windows sees.
- **"controller did not answer"**: close DJI Assistant; only one program can
  hold the serial port. The same goes for a second copy of `dji-rc`.
- **`build.cmd` "is not recognized"**: run it as `.\build.cmd`.
- **The controller beeps**: that is its own idle warning. Move a stick.
- **Keys stay down**: they are released on Ctrl+C and when the window closes.
  If the process is killed, press the key once on the keyboard.

## Licence

[MIT](LICENSE).

## Credits

The frame format and checksum seeds come from the
[dji-firmware-tools](https://github.com/o-gs/dji-firmware-tools) dissectors.
The simulator-mode and channel requests were first shown to work on the RC-N1
by [DJI_RC-N1_SIMULATOR_FLY_DCL](https://github.com/IvanYaky/DJI_RC-N1_SIMULATOR_FLY_DCL)
and [DJI_RCN1_for_drone_simulators](https://github.com/pverhaert/DJI_RCN1_for_drone_simulators).
No code from those projects is used here; where the buttons and the mode
switch are reported was measured for this project. The ViGEmBus interface constants in
`src/ViGEmPad.cs` follow ViGEmClient's `BusShared.h` (MIT, Nefarius Software
Solutions e.U.). DJI is a trademark of its owner; this project is not
affiliated with DJI.
