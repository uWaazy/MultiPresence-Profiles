# Ready or Not

- **Processes**: `ReadyOrNot-Win64-Shipping.exe`, `ReadyOrNotXBoxPC-WinGDK-Shipping.exe`
- **Method**: Unreal Engine 5.3 memory reading via RIP-relative AOB signatures (`GWorld` and `GNames`)

## AOB Signatures (UE 5.3 / Win64 & WinGDK)

- **GWorld**: `48 8B 1D ?? ?? ?? ?? 48 85 DB 74 ?? 41 B0 01`
- **GNames**: `48 8D 0D ?? ?? ?? ?? E8 ?? ?? ?? ?? C6 05 ?? ?? ?? ?? 01 0F 10`

## Key Offsets

| Structure | Field | Offset |
|---|---|---|
| `UObject` | `ClassPrivate` / `NamePrivate` | `0x10` / `0x18` |
| `UWorld` | `GameState` / `OwningGameInstance` | `0x158` / `0x1B8` |
| `AGameStateBase` | `PlayerArray` | `0x2B8` |
| `ACoopGS` | `MissionObjectives` (`TArray<AObjective*>`) | `0x560` |
| `ACoopGS` | `bMissionSoftCompleted` | `0x979` |
| `AObjective` | `ObjectiveStatus` (`0=InProgress, 1=Complete, 2=Failed`) | `0x328` |
| `UGameInstance` | `LocalPlayers` (`TArray<ULocalPlayer*>`) | `0x38` |
| `ULocalPlayer` | `PlayerController` | `0x30` |
| `APlayerController` | `AcknowledgedPawn` | `0x348` |
| `AReadyOrNotCharacter` | `CharacterHealth` | `0x900` |
| `UCharacterHealthComponent` | `HealthStatus` (`0..5`) | `0x160` |

## Tracked States

- Main Menu
- Police Station (Lobby) & Training (Killhouse) with `Solo` / `Co-op (X/5)` player count
- Active Mission name (Base Game, *Los Sueños Stories* free update, and paid DLC tagging):
  - `[DLC: Home Invasion]` — *Dormitories*, *Narcos*, *Lawmaker*
  - `[DLC: Dark Waters]` — *Mirage at Sea*, *Leviathan*, *3 Letter Triad*
  - `[DLC: Boiling Point]` — *No Good Deed*, *All Gods Burn*, *A New America*
- Live mission objectives progress (`Objectives: X/Y` or `Mission Complete`)
- Live player health status (`Healthy`, `Injured`, `Downed`, `Incapacitated`, `Dead`, `Arrested`)
