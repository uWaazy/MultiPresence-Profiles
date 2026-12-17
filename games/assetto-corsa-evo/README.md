# Assetto Corsa EVO (v2)

- **Version**: `v2`
- **Process**: `AssettoCorsaEVO.exe`
- **Data source**: Shared Memory Read-Only (`Local\acevo_pmf_static` and `Local\acevo_pmf_graphics`, `#pragma pack(4)`, UTF-8)

## Key Offsets (v0.9.1)

| Shared Memory | Field | Offset | Type |
|---|---|---|---|
| `SPageFileStaticEvo` | `session` | `0x20` | `int32` |
| `SPageFileStaticEvo` | `session_name` | `0x24` | `char[33]` UTF-8 |
| `SPageFileStaticEvo` | `is_online` | `0x56` | `bool` |
| `SPageFileStaticEvo` | `track` | `0x88` | `char[33]` UTF-8 |
| `SPageFileGraphicEvo` | `packet_id` / `status` | `0x00` / `0x04` | `int32` |
| `SPageFileGraphicEvo` | `air_temp_c` | `0x75` | `int8` |
| `SPageFileGraphicEvo` | `time_hours` / `time_minutes` | `0xAC` / `0xB0` | `int32` |
| `SPageFileGraphicEvo` | `car_location` | `0x56C` | `int32` |
| `SPageFileGraphicEvo` | `current_pos` / `total_drivers` | `0x954` / `0x958` | `uint32` |
| `SPageFileGraphicEvo` | `best_lap_ms` | `0x960` | `int32` |
| `SPageFileGraphicEvo` | `session_state` | `0x9AC` | struct |
| `SPageFileGraphicEvo` | `best_lap_str` | `0xAF4` | `char[15]` UTF-8 |
| `SPageFileGraphicEvo` | `car_model` | `0xC0E` | `char[33]` UTF-8 |
| `SPageFileGraphicEvo` | `is_in_pit_box` / `is_in_pit_lane` | `0xC2F` / `0xC30` | `bool` |

## Tracked States

- Main Menu (when `status == 0`, stale `packet_id`, or empty track)
- On Track:
  - Session type + `Single Player` / `Multiplayer`
  - Position (`P1/20`), remaining time or lap progress, Replay / Paused / In Pits / Final Lap
  - Best lap time
  - Car display name (including automatic resolution of `"Modded Car"` via `%USERPROFILE%\Saved Games\ACE\last_season.seasondefinition` and `mods\*.json`)
  - Track name + hover tooltip with in-game clock, air temperature, and best lap

## Notes

- Shared memory is opened strictly **Read-Only** (`MemoryMappedFile.OpenExisting(..., Read)`) so the game's third-party shared-memory conflict check is never triggered.

## Changes in v2

- Free Roam detection by session text and session type, with its own line (label + server name, no time/lap).
- Server name shown when it is not generic; generic names fall back to "Multiplayer".
- "Final Lap" only appears when a total lap count is available.
- Documented layout offsets: `TrackConfig 0xA9`, `SmVersion`, `AcVersion`, `CarCoordinates 0xC34`.
