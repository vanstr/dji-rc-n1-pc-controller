# What the RC-N1 sends over USB

Measured on one DJI RC-N1 (model RC231, the Mini 2 controller) on Windows 11.
Other firmware versions may differ; `dji-rc monitor` shows the raw data.

## USB

| | |
|---|---|
| Port | USB-C on the bottom edge. The top port is for the phone and does not enumerate on a PC. |
| IDs | VID `2CA3`, PID `1020`, composite device |
| Interface 0, 1 | "MA Channel", "HS-Data Channel": no driver, not needed |
| Interface 2 | Serial port (Windows `usbser`). **This one speaks DUML.** |
| Interface 4 | Second serial port. Silent to DUML requests. |

Windows names both ports "USB Serial Device (COMx)", so the program tries each
and keeps the one that answers. DTR must be asserted or the controller stays
silent. The baud rate is irrelevant (USB CDC); 115200 is used.

## Frame format (DUML v1)

```
55 | len_lo | len_hi+ver | crc8 | src | dst | seq_lo seq_hi | type | set | id | payload... | crc16_lo crc16_hi
```

- `len` is the whole frame, 10 bits. The upper 6 bits of the 16-bit field are the version (1).
- `crc8` covers the first three bytes: reflected polynomial `0x8C`, seed `0x77`.
- `crc16` covers everything before it: reflected polynomial `0x8408`, seed `0x3692`, little-endian.
- The PC is address `0x0A`, the controller `0x06`. Requests use type `0x40`; replies have bit `0x80` set.
- Replies from this controller pass both checksums.

Reference request, "read channel values": `55 0d 04 33 0a 06 eb 34 40 06 01 74 24`.

## Requests used

All are in command set `06` (remote controller).

| Id | Payload | Purpose |
|---|---|---|
| `24` | `01` | Simulator mode on. Sent once after connecting. Without it the stick values update slowly. A power cycle resets it. |
| `01` | none | Channel values: sticks and wheel. |
| `27` | none | Detection info: buttons and the mode switch. |

Polling both at 100 Hz gives about 70 replies per second each.

## Frame `06/01`: channel values (25-byte payload)

Byte 0 is a status byte. Eight 16-bit little-endian values follow, one every
three bytes starting at offset 2. Each runs 364 .. 1024 .. 1684.

| Offset | Control | Low value | High value |
|---|---|---|---|
| 2 | Right stick, horizontal | left | right |
| 5 | Right stick, vertical | down | up |
| 8 | Left stick, vertical | down | up |
| 11 | Left stick, horizontal | left | right |
| 14 | Gimbal wheel | one way | the other |
| 17, 20, 23 | Unused, stay at 1024 | | |

## Frame `06/27`: detection info (45-byte payload)

| Offset | Content |
|---|---|
| 4 | `0x10` while the left stick is at its lower limit; other bits not explored |
| 5..14 | Five raw 16-bit stick and wheel readings (about 2000 at rest). They jitter by a count or two. |
| 17 | Mode switch in bits `0x30`: Cine `0x20`, Normal `0x10`, Sport `0x00` |
| 18 | Buttons, one bit each (below) |
| 19 | Changes between sessions (`0x16`, `0x17` seen); meaning unknown |

Byte 18:

| Bit | Button |
|---|---|
| `0x02` | Fn |
| `0x04` | Photo/video toggle |
| `0x20` and `0x40` | Shutter / record. Both bits always change together. |
| `0x80` | Pause / RTH, for as long as it is held |
| `0x01` | Raised for about 0.2 s after a *short* tap of pause/RTH is released. A long hold does not produce it. |

## Other frames seen

| Frame | Payload | Notes |
|---|---|---|
| `06/26` | 8 bytes | Four stick values, pushed by the controller without being asked, about 65 per second in simulator mode. No wheel, no buttons. |
| `06/04` | 17 bytes | Eight 16-bit values from offset 1; same data as `06/01`. |
| `06/1E` | 6 bytes | Pushed every few seconds; looks like battery (`64` = 100 %). |
| `06/25` | 1 byte | Simulator mode state (`01`). |
| `06/2E` | 3 bytes | `00 01 01`; did not change with any control. |

No reply came to `06/05`, `06/4C` or `06/51`.

## Not explored

- The power button.
- Requests that set, calibrate or pair anything. The program never sends them.
- Whether the mapping holds on other firmware versions or on the RC-N2/RC-N3.
