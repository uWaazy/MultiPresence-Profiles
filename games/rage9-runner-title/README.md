# RAGE 9 Console Runner Title (v4.1)

- **Version**: `v4.1`
- **Top-ranked supported ports**:
  - **LarpMoreBetter (0.9.0+ Moonshot)**: `larp.exe`, `larp-znver5.exe`, `larp-bench.exe`, `larp-diag.exe`, `larp-amd.exe`, `larp-neo.exe`, `larp-city.exe`, `larp-nvidia.exe` (including `tools\larp_runtime*.dll` runtime counters & texture/shader bake logs)
  - **Tequila** *(VODKA successor)*: `tequila.exe`, `tequila-native.exe`
  - **VODKA / VODKA Continued**: `vodka.exe`, `vodka-rdna.exe`, `vodka-continued.exe`
  - **Clancy / PengVIn / VIctory / coroq / jaxe**: `clancy.exe`, `pengvin.exe`, `bogdy.exe`, `victory-bogdy.exe`, `victory-suspect.exe`, `suspect.exe`, `coroq-engine.exe`, `coroq.exe`, `jaxe.exe`
- **Other supported host runners**: `doomsday.exe`, `darner.exe`, `foxhound.exe`, `victory.exe`, `ReVictory.exe`, `ReVictory-RDNA3.exe`, `leila.exe`, `MiniXS.exe`, `mandy.exe`, `cnf.exe`, `kelvaroq.exe`, `xcl.exe`, `xwine1.exe`, or any compatible PC runner loading a large (`>= 100 MB`) 64-bit guest PE image
- **Method**: Runner-agnostic guest PE discovery (PEB `InLoadOrderModuleList` + manual `VirtualAlloc` PE header probing + ASLR relocation log fallback) + RIP-relative AOB signatures inside `.text`

## Architecture

1. **Multi-Layer Guest PE Discovery (`v2`)**:
   - **Layer 1 (DLL-backed runners)**: Enumerates 64-bit loaded modules via PEB (`InLoadOrderModuleList`) and locates the largest PE image (`>= 100 MB`).
   - **Layer 2 (Manual-mapped runners)**: Validates 64-bit PE headers (`MZ` / `PE\0\0` / x64 / `SizeOfImage >= 100 MB`) at `0x140000000` and scans committed regions via `VirtualQueryEx` on 64-bit hosts.
   - **Layer 3 (Relocated ASLR fallback under WoW64)**: Reads the relocated `mapped at 0x...` address from the active runner `logs/<run>/play.log` and validates the PE header before scanning `.text`.
2. **Native Presence Block (offline-safe)**: Reads the engine's internal Rich Presence struct in `.data` (template hash, game mode hash, and packed `(attrHash, valueHash)` pairs for activity, region, active character, and chapter/prologue), which stays updated even without online services.
3. **Active Radio Station (SwissTable)**: Resolves the radio station manager and entity manager pointers, computes the local player key, and performs a direct read-only SwissTable lookup (`bucketsPtr`, stride `0x110`, 16 control bytes + 16 `(key, value)` slots) to extract the currently playing station metadata hash.
4. **Active Mission Slots**: Reads primary and secondary mission slots (`PlaythroughId != 0` + `ContentId` hash) with localized `en`/`pt` label support.
5. **Runner Pipeline Progress (`v2`)**:
   - Scans the runner's main module `.text` for atomic preload counters (`done`, `remaining`, `compiled`, `cached`).
   - For batch-compile runners (such as `doomsday.exe pipelines compile`), tails the active `logs/*-compile/play.log` with shared read access and tracks `made` vs `loaded` deltas to accurately distinguish **Compiling pipelines** vs **Loading pipelines (cache)** even when resuming a partial cache.

## Configurable Hash Catalogs

Populate the public static dictionaries at startup to map engine hashes to custom display names:

- `Rage9RunnerProvider.CharacterCatalog`
- `Rage9RunnerProvider.RegionCatalog`
- `Rage9RunnerProvider.RadioStationCatalog`
- `Rage9RunnerProvider.MissionCatalog`

Raw hashes are also exposed on `PresenceSnapshot.Tokens` (`region_hash`, `radio_hash`, `mission_hash`, `pipelines_done`, `pipelines_remaining`, `pipelines_total`, `pipelines_pct`, `pipelines_mode`).

## Changes in v3

- Mission and region names resolved via CText/GXT2, with a built-in region catalog.
- Dynamic location from interior and HUD area names.
- Radio track info: current song and artist with rotation; radio is hidden when off, and suppressed during missions.
- Random events shown with their own name.
- Pipeline progress split into Compiling / Loading / Compiling shaders, with log readers for prepare, launcher and play logs.

## Changes in v4

- Reads and validates story completion percentage via a RIP-relative signature, exposed as `story_progress`.
- Reads recent `prewarm-progress.json` records, checks their process and timestamp, and distinguishes shader compilation from pipeline compilation and cache loading.

## Changes in v4.1

- Added top-ranked PortWatch / XSEmu runner executables: **Tequila** (`tequila.exe`, `tequila-native.exe`), **VODKA Continued** (`vodka-continued.exe`, `vodka-rdna.exe`), **LarpMoreBetter 0.9.0+ Moonshot** variants, **Clancy**, **PengVIn**, **VIctory Bogdy**, **VIctory Suspect**, **coroq**, and **jaxe**.
- Extended `RunnerPipelinePattern` AOB scanning to loaded `larp_runtime*.dll` modules (`larp_runtime.dll`, `larp_runtime_znver5.dll`) for LarpMoreBetter 0.9.0+.
- Improved `logs\prewarm-progress.json` matching to accept parent/child helper PIDs within the same runner directory and expanded `logs\` lookup up to grandparent directories (`bin\`, `tools\`).
- Added shared read-only fallback for `logs\native-setup.log` and `larp-startup.log`, including texture pack baking/preparation (`Preparing textures`) status.
- Updated ratio/title parsing to support thousands separators (`319 / 25,707`, `319 / 25.707`) and `baking`, `prewarm`, `warming`, and `texture`/`textura` terms.
