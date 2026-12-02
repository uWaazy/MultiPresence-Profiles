using System;
using System.Collections.Generic;
using System.Text;
using MultiPresenceProfiles.Common;

namespace MultiPresenceProfiles.Games.ReadyOrNot;

public static class ReadyOrNotProvider
{
	public const string CanonicalGameName = "Ready or Not";

	private const string GWorldPattern = "48 8B 1D ?? ?? ?? ?? 48 85 DB 74 ?? 41 B0 01";
	private const string GNamesPattern = "48 8D 0D ?? ?? ?? ?? E8 ?? ?? ?? ?? C6 05 ?? ?? ?? ?? 01 0F 10";

	private const ulong OffUObjectClass = 0x10;
	private const ulong OffUObjectName = 0x18;
	private const ulong OffWorldGameState = 0x158;
	private const ulong OffWorldGameInstance = 0x1B8;
	private const ulong OffGameInstanceLocalPlayers = 0x38;
	private const ulong OffLocalPlayerController = 0x30;
	private const ulong OffPcAcknowledgedPawn = 0x348;

	private const ulong OffGsPlayerArray = 0x2B8;
	private const ulong OffGsMissionObjectives = 0x560;
	private const ulong OffGsMissionSoftCompleted = 0x979;
	private const ulong OffObjectiveStatus = 0x328;

	private const ulong OffPawnCharacterHealth = 0x900;
	private const ulong OffHealthStatus = 0x160;

	private sealed class MissionEntry
	{
		public string DisplayName { get; }
		public string DlcName { get; }

		public MissionEntry(string displayName, string dlcName = null)
		{
			DisplayName = displayName;
			DlcName = dlcName;
		}
	}

	private static readonly List<KeyValuePair<string, MissionEntry>> MissionCatalog = new List<KeyValuePair<string, MissionEntry>>
	{
		new KeyValuePair<string, MissionEntry>("gas", new MissionEntry("Thank You, Come Again")),
		new KeyValuePair<string, MissionEntry>("streamer", new MissionEntry("23 Megabytes a Second")),
		new KeyValuePair<string, MissionEntry>("apartments", new MissionEntry("Stolen Valor")),
		new KeyValuePair<string, MissionEntry>("meth", new MissionEntry("Twisted Nerve")),
		new KeyValuePair<string, MissionEntry>("agency", new MissionEntry("The Spider")),
		new KeyValuePair<string, MissionEntry>("penthouse", new MissionEntry("Ides of March")),
		new KeyValuePair<string, MissionEntry>("campus", new MissionEntry("Elephant")),
		new KeyValuePair<string, MissionEntry>("school", new MissionEntry("Elephant")),
		new KeyValuePair<string, MissionEntry>("farm", new MissionEntry("Carriers of the Vine")),
		new KeyValuePair<string, MissionEntry>("valley", new MissionEntry("Valley of the Dolls")),
		new KeyValuePair<string, MissionEntry>("hospital", new MissionEntry("Relapse")),
		new KeyValuePair<string, MissionEntry>("club", new MissionEntry("Neon Tomb")),
		new KeyValuePair<string, MissionEntry>("dealer", new MissionEntry("Buy Cheap, Buy Twice")),
		new KeyValuePair<string, MissionEntry>("datacenter", new MissionEntry("Sinuous Trail")),
		new KeyValuePair<string, MissionEntry>("hotel", new MissionEntry("Sins of the Father")),
		new KeyValuePair<string, MissionEntry>("ridge", new MissionEntry("A Lethal Obsession")),
		new KeyValuePair<string, MissionEntry>("coyote", new MissionEntry("Rust Belt")),
		new KeyValuePair<string, MissionEntry>("importer", new MissionEntry("Greased Palms")),
		new KeyValuePair<string, MissionEntry>("port", new MissionEntry("Hide and Seek")),
		new KeyValuePair<string, MissionEntry>("ends_of_the_earth", new MissionEntry("Ends of the Earth")),
		new KeyValuePair<string, MissionEntry>("beachfront", new MissionEntry("Ends of the Earth")),

		new KeyValuePair<string, MissionEntry>("homeless", new MissionEntry("Dormitories", "Home Invasion")),
		new KeyValuePair<string, MissionEntry>("dorm", new MissionEntry("Dormitories", "Home Invasion")),
		new KeyValuePair<string, MissionEntry>("narcos", new MissionEntry("Narcos", "Home Invasion")),
		new KeyValuePair<string, MissionEntry>("lawmaker", new MissionEntry("Lawmaker", "Home Invasion")),
		new KeyValuePair<string, MissionEntry>("mansion", new MissionEntry("Lawmaker", "Home Invasion")),

		new KeyValuePair<string, MissionEntry>("yacht", new MissionEntry("Mirage at Sea", "Dark Waters")),
		new KeyValuePair<string, MissionEntry>("boat", new MissionEntry("Mirage at Sea", "Dark Waters")),
		new KeyValuePair<string, MissionEntry>("mirage", new MissionEntry("Mirage at Sea", "Dark Waters")),
		new KeyValuePair<string, MissionEntry>("oilrig", new MissionEntry("Leviathan", "Dark Waters")),
		new KeyValuePair<string, MissionEntry>("rig", new MissionEntry("Leviathan", "Dark Waters")),
		new KeyValuePair<string, MissionEntry>("leviathan", new MissionEntry("Leviathan", "Dark Waters")),
		new KeyValuePair<string, MissionEntry>("island", new MissionEntry("3 Letter Triad", "Dark Waters")),
		new KeyValuePair<string, MissionEntry>("triad", new MissionEntry("3 Letter Triad", "Dark Waters")),

		new KeyValuePair<string, MissionEntry>("pier", new MissionEntry("No Good Deed", "Boiling Point")),
		new KeyValuePair<string, MissionEntry>("bank", new MissionEntry("All Gods Burn", "Boiling Point")),
		new KeyValuePair<string, MissionEntry>("tower", new MissionEntry("A New America", "Boiling Point")),

		new KeyValuePair<string, MissionEntry>("hunger", new MissionEntry("Hunger Strike")),
		new KeyValuePair<string, MissionEntry>("fastfood", new MissionEntry("Hunger Strike")),
		new KeyValuePair<string, MissionEntry>("fast_food", new MissionEntry("Hunger Strike")),
		new KeyValuePair<string, MissionEntry>("stolen", new MissionEntry("Stolen Valor")),
	};

	private static int cachedProcessId;
	private static ulong cachedGWorldAddr;
	private static ulong cachedGNamesAddr;
	private static DateTime nextScanUtc = DateTime.MinValue;

	public static bool Read(IMemoryAccessor mem, PresenceSnapshot snap)
	{
		try
		{
			if (mem == null || !mem.IsAttached)
			{
				return false;
			}

			int pid = mem.AttachedProcess?.Id ?? 0;
			if (pid <= 0)
			{
				return false;
			}

			if (pid != cachedProcessId)
			{
				Reset();
				cachedProcessId = pid;
			}

			if ((cachedGWorldAddr == 0 || cachedGNamesAddr == 0) && DateTime.UtcNow >= nextScanUtc)
			{
				ScanSignatures(mem);
			}

			if (cachedGWorldAddr == 0 || cachedGNamesAddr == 0)
			{
				return SetMainMenu(snap);
			}

			ulong world = mem.Read<ulong>(cachedGWorldAddr, true);
			if (world < 0x10000)
			{
				return SetMainMenu(snap);
			}

			string worldName = ReadObjectName(mem, world);
			ulong gs = mem.Read<ulong>(world + OffWorldGameState, true);
			string gsClass = gs >= 0x10000 ? ReadObjectClassName(mem, gs) : "";

			if (string.IsNullOrWhiteSpace(worldName)
				|| worldName.IndexOf("MainMenu", StringComparison.OrdinalIgnoreCase) >= 0
				|| worldName.IndexOf("Startup", StringComparison.OrdinalIgnoreCase) >= 0
				|| worldName.IndexOf("Transition", StringComparison.OrdinalIgnoreCase) >= 0)
			{
				return SetMainMenu(snap);
			}

			int playerCount = 1;
			if (gs >= 0x10000)
			{
				int rawCount = mem.Read<int>(gs + OffGsPlayerArray + 8, true);
				if (rawCount >= 1 && rawCount <= 16)
				{
					playerCount = rawCount;
				}
			}

			string squadLabel = playerCount > 1 ? $"Co-op ({playerCount}/5)" : "Solo";

			if (worldName.IndexOf("Station", StringComparison.OrdinalIgnoreCase) >= 0
				|| worldName.IndexOf("Lobby", StringComparison.OrdinalIgnoreCase) >= 0
				|| gsClass.IndexOf("Lobby", StringComparison.OrdinalIgnoreCase) >= 0)
			{
				snap.Details = "At Police Station (Lobby)";
				snap.State = squadLabel;
				snap.Set("location", "Police Station");
				snap.Set("players", playerCount);
				return true;
			}

			if (worldName.IndexOf("Killhouse", StringComparison.OrdinalIgnoreCase) >= 0
				|| worldName.IndexOf("Tut", StringComparison.OrdinalIgnoreCase) >= 0)
			{
				snap.Details = "Training (Killhouse)";
				snap.State = squadLabel;
				snap.Set("location", "Killhouse");
				return true;
			}

			MissionEntry mission = ResolveMission(worldName);
			string missionTitle = mission.DisplayName;
			string dlcTag = !string.IsNullOrEmpty(mission.DlcName) ? $" [DLC: {mission.DlcName}]" : "";

			int objDone = 0;
			int objTotal = 0;
			bool softComplete = false;

			if (gs >= 0x10000)
			{
				ulong objData = mem.Read<ulong>(gs + OffGsMissionObjectives, true);
				int objCount = mem.Read<int>(gs + OffGsMissionObjectives + 8, true);
				if (objData >= 0x10000 && objCount > 0 && objCount <= 32)
				{
					objTotal = objCount;
					for (int i = 0; i < objCount; i++)
					{
						ulong objPtr = mem.Read<ulong>(objData + (ulong)(i * 8), true);
						if (objPtr >= 0x10000)
						{
							byte st = mem.Read<byte>(objPtr + OffObjectiveStatus, true);
							if (st == 1)
							{
								objDone++;
							}
						}
					}
				}

				softComplete = mem.Read<byte>(gs + OffGsMissionSoftCompleted, true) != 0;
			}

			string healthLabel = ReadPlayerHealthLabel(mem, world);

			snap.Details = $"{missionTitle}{dlcTag}";

			var stateParts = new List<string>(3);
			if (playerCount > 1)
			{
				stateParts.Add(squadLabel);
			}

			if (softComplete || (objTotal > 0 && objDone >= objTotal))
			{
				stateParts.Add("Mission Complete");
			}
			else if (objTotal > 0)
			{
				stateParts.Add($"Objectives: {objDone}/{objTotal}");
			}

			if (!string.IsNullOrEmpty(healthLabel))
			{
				stateParts.Add(healthLabel);
			}

			snap.State = stateParts.Count > 0 ? string.Join(" \u2022 ", stateParts) : squadLabel;

			snap.Set("mission", missionTitle);
			snap.Set("dlc", mission.DlcName ?? "");
			snap.Set("objectives_done", objDone);
			snap.Set("objectives_total", objTotal);
			snap.Set("health_status", healthLabel ?? "");
			snap.Set("players", playerCount);
			return true;
		}
		catch
		{
			return false;
		}
	}

	public static void Reset()
	{
		cachedProcessId = 0;
		cachedGWorldAddr = 0;
		cachedGNamesAddr = 0;
		nextScanUtc = DateTime.MinValue;
	}

	private static bool SetMainMenu(PresenceSnapshot snap)
	{
		snap.Details = "In Main Menu";
		snap.State = null;
		return true;
	}

	private static void ScanSignatures(IMemoryAccessor mem)
	{
		nextScanUtc = DateTime.UtcNow.AddSeconds(5);

		if (cachedGWorldAddr == 0)
		{
			ulong addr = mem.FindSignatureAddress(GWorldPattern);
			if (addr != 0)
			{
				int disp = mem.Read<int>(addr + 3, true);
				cachedGWorldAddr = (ulong)((long)(addr + 7) + disp);
			}
		}

		if (cachedGNamesAddr == 0)
		{
			ulong addr = mem.FindSignatureAddress(GNamesPattern);
			if (addr != 0)
			{
				int disp = mem.Read<int>(addr + 3, true);
				cachedGNamesAddr = (ulong)((long)(addr + 7) + disp);
			}
		}
	}

	private static string ReadPlayerHealthLabel(IMemoryAccessor mem, ulong world)
	{
		ulong gi = mem.Read<ulong>(world + OffWorldGameInstance, true);
		if (gi < 0x10000) return null;

		ulong lpData = mem.Read<ulong>(gi + OffGameInstanceLocalPlayers, true);
		int lpCount = mem.Read<int>(gi + OffGameInstanceLocalPlayers + 8, true);
		if (lpData < 0x10000 || lpCount <= 0) return null;

		ulong lp = mem.Read<ulong>(lpData, true);
		if (lp < 0x10000) return null;

		ulong pc = mem.Read<ulong>(lp + OffLocalPlayerController, true);
		if (pc < 0x10000) return null;

		ulong pawn = mem.Read<ulong>(pc + OffPcAcknowledgedPawn, true);
		if (pawn < 0x10000) return null;

		ulong healthComp = mem.Read<ulong>(pawn + OffPawnCharacterHealth, true);
		if (healthComp < 0x10000) return null;

		byte status = mem.Read<byte>(healthComp + OffHealthStatus, true);
		switch (status)
		{
			case 0: return "Healthy";
			case 1: return "Injured";
			case 2: return "Downed";
			case 3: return "Incapacitated";
			case 4: return "Dead";
			case 5: return "Arrested";
			default: return null;
		}
	}

	private static MissionEntry ResolveMission(string worldName)
	{
		string lower = worldName.ToLowerInvariant();
		foreach (var kv in MissionCatalog)
		{
			if (lower.Contains(kv.Key))
			{
				return kv.Value;
			}
		}

		string cleaned = worldName;
		if (cleaned.StartsWith("RoN_", StringComparison.OrdinalIgnoreCase))
		{
			cleaned = cleaned.Substring(4);
		}
		int idx = cleaned.IndexOf("_Core", StringComparison.OrdinalIgnoreCase);
		if (idx > 0)
		{
			cleaned = cleaned.Substring(0, idx);
		}
		cleaned = cleaned.Replace("_", " ").Trim();
		return new MissionEntry(string.IsNullOrWhiteSpace(cleaned) ? worldName : cleaned);
	}

	private static string ReadObjectName(IMemoryAccessor mem, ulong obj)
	{
		if (obj < 0x10000) return "";
		uint idx = mem.Read<uint>(obj + OffUObjectName, true);
		return ReadFName(mem, idx);
	}

	private static string ReadObjectClassName(IMemoryAccessor mem, ulong obj)
	{
		if (obj < 0x10000) return "";
		ulong cls = mem.Read<ulong>(obj + OffUObjectClass, true);
		return ReadObjectName(mem, cls);
	}

	private static string ReadFName(IMemoryAccessor mem, uint nameIndex)
	{
		if (cachedGNamesAddr == 0 || nameIndex == 0 || nameIndex > 0x2000000)
		{
			return "";
		}

		uint block = nameIndex >> 16;
		uint offset = nameIndex & 0xFFFF;
		ulong blockPtr = mem.Read<ulong>(cachedGNamesAddr + 0x10 + (ulong)block * 8, true);
		if (blockPtr < 0x10000)
		{
			return "";
		}

		ulong entryAddr = blockPtr + (ulong)offset * 2;
		ushort header = mem.Read<ushort>(entryAddr, true);
		int length = header >> 6;
		bool isWide = (header & 1) != 0;
		if (length <= 0 || length > 256)
		{
			return "";
		}

		return mem.ReadString(
			entryAddr + 2,
			isWide ? length * 2 : length,
			true,
			isWide ? Encoding.Unicode : Encoding.UTF8,
			false);
	}
}
