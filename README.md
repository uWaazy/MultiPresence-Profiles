# MultiPresence-Profiles

Custom game profiles and memory providers adapted for integration into [MultiPresence](https://github.com/Dekirai/MultiPresence).

## Structure

- `Common/ProfileTypes.cs` — Minimal interfaces (`IMemoryAccessor`, `PresenceSnapshot`) used to keep each game provider independent from external frameworks.
- `games/` — One folder per game with its provider source, offsets/signatures notes, and any required bridge module.

## Games

| Game | Version | Process | Method | Folder |
|---|---|---|---|---|
| **Approximately Up** | `v1` | `ApproximatelyUp.exe` | IL2CPP memory (`GameAssembly.dll`) + save JSON fallback | [approximately-up](games/approximately-up/) |
| **Assetto Corsa EVO** | `v2` | `AssettoCorsaEVO.exe` | Shared memory Read-Only (`acevo_pmf_static` / `acevo_pmf_graphics`) + mod car resolver | [assetto-corsa-evo](games/assetto-corsa-evo/) |
| **eFootball PES 2021** / **Football Life** | `v3` | `PES2021.exe`, `FL24.exe`, `FL25.exe`, `FL26.exe`, `FL27.exe`, `FL_2024.exe`, `FL_2025.exe`, `FL_2026.exe`, `FL_2027.exe` | Sider 7 Lua bridge (`pes_rpc.json`) + memory offsets | [efootball-pes-2021](games/efootball-pes-2021/) |
| **Le Mans Ultimate** | `v2` | `Le Mans Ultimate.exe`, `LeMansUltimate.exe` | Shared memory (`LMU_Data`) | [le-mans-ultimate](games/le-mans-ultimate/) |
| **RAGE 9 Console Runner Title** | `v4.1` | **Top-ranked ports:** `larp.exe` / `larp-znver5.exe` (LarpMoreBetter 0.9.0+), `tequila.exe` / `tequila-native.exe` (Tequila), `vodka.exe` / `vodka-continued.exe` (VODKA), `clancy.exe`, `pengvin.exe`, `bogdy.exe` / `victory-bogdy.exe`, `victory-suspect.exe`, `coroq-engine.exe`, `jaxe.exe`, `doomsday.exe`, `darner.exe` (runner-agnostic) | PEB + manual-mapped PE discovery + ASLR fallback + RIP-relative AOBs + runtime DLL pipeline counters + SwissTable radio + live shader/pipeline/bake progress | [rage9-runner-title](games/rage9-runner-title/) |
| **Ready or Not** | `v1` | `ReadyOrNot-Win64-Shipping.exe`, `ReadyOrNotXBoxPC-WinGDK-Shipping.exe` | Unreal Engine 5.3 AOB (`GWorld` / `GNames`) | [ready-or-not](games/ready-or-not/) |

