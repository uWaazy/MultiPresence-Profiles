# Le Mans Ultimate (v2)

- **Version**: `v2`
- **Processes**: `Le Mans Ultimate.exe`, `LeMansUltimate.exe`
- **Data source**: Shared memory (`LMU_Data` / `Local\LMU_Data` memory-mapped file)

## Tracked States

- Main Menu (when `mNumVehicles <= 0`, `mCurrentET` is stale, or no player vehicle is present)
- On Track:
  - Track name, car name, vehicle class
  - Session type (`Practice`, `Qualifying`, `Race`, etc.)
  - Current position within the class (`P1/38`), current lap, remaining session time or lap count

## Changes in v2

- Fixed the shared memory layout for LMU 1.5/1.6: scoring info is 548 bytes, each vehicle scoring entry is 584 bytes (`mIsPlayer` at `+196`, `mPlace` at `+199`, `mVehicleClass` at `+200`, `mVehFilename` at `+544`) and `mGamePhase` is a single byte.
- Reads `mVehicleModel` from the player's telemetry entry (`telemetry` at `+128464`, entries of 1888 bytes, model at `+796`) and resolves the car by model and year, with folder and keyword fallbacks.
- Added Watkins Glen, Indianapolis Road Course and the Chevrolet Camaro ZL1 (Garage 56).
- Image cycle: the large image alternates car (10 s) and track (5 s). The small image is no longer used for car or track, so it stays free for driver badges.
