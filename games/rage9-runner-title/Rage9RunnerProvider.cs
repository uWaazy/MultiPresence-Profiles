using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.Serialization;
using System.Text;
using System.Text.RegularExpressions;
using MultiPresenceProfiles.Common;

namespace MultiPresenceProfiles.Games.Rage9RunnerTitle;

public static class Rage9RunnerProvider
{
	public const string ProfileVersion = "v4.1";
	public const string CanonicalGameName = "Rage9 Runner Title";

	public static readonly string[] KnownRunnerProcesses =
	{
		"doomsday",
		"clancy",
		"vodka",
		"vodka-rdna",
		"vodka-continued",
		"tequila",
		"tequila-native",
		"larp",
		"larp-znver5",
		"larp-bench",
		"larp-diag",
		"larp-amd",
		"larp-neo",
		"larp-city",
		"larp-nvidia",
		"darner",
		"foxhound",
		"victory",
		"ReVictory",
		"ReVictory-RDNA3",
		"leila",
		"MiniXS",
		"mandy",
		"cnf",
		"kelvaroq",
		"xcl",
		"xwine1",
		"pengvin",
		"bogdy",
		"victory-bogdy",
		"victory-suspect",
		"suspect",
		"coroq-engine",
		"coroq",
		"jaxe"
	};

	private const int MinGuestImageBytes = 100 * 1024 * 1024;
	private const ulong FallbackTextScanBytes = 104UL * 1024 * 1024;

	// RIP-relative AOB signatures inside the guest .text section
	private const string RpBlockPattern = "44 8B 76 10 4D 85 F6 74 2E 4D 89 F0 48 8D 56 14 49 C1 E0 03 44 39 35 ?? ?? ?? ?? 73 07 44 89 35 ?? ?? ?? ?? 48 8D 0D ?? ?? ?? ??";
	private const string RadioManagerPattern = "48 89 CF 48 8B 0D ?? ?? ?? ?? 48 89 D6 E8 ?? ?? ?? ?? 31 C9 48 39 F8 0F 95 C1 C5 FA 10 44 8E 08";
	private const string RadioEmitterPattern = "8B 89 A0 0F 00 00 48 8B 96 A8 0F 00 00 E8 36 00 00 00 48 85 C0 74 09 80 B8 D7 03 00 00 00";
	private const string MissionBlockPattern = "48 8D 05 ?? ?? ?? ?? 4C 8D 15 ?? ?? ?? ?? 44 89 4C 24 20 45 89 CC B9 B1 96 4D 1E";
	private const string ActiveMissionPattern = "89 05 ?? ?? ?? ?? C7 05 ?? ?? ?? ?? 10 00 00 00 C5 F8 11 35 ?? ?? ?? ?? C5 F8 11 35 ?? ?? ?? ?? C5 F8 11 35";
	private const string CTextPoolPattern = "56 48 83 EC 20 89 CE 48 8D 0D ?? ?? ?? ?? 89 F2 E8 ?? ?? ?? ?? 84 C0 74 24 48 8D 0D";
	private const string InteriorPlacePattern = "8B 05 ?? ?? ?? ?? 89 02 8B 05 ?? ?? ?? ?? 41 89 00 C3 CC CC CC CC CC CC CC CC CC CC CC CC CC CC 8B 41 20 89 02 8B 41 24 41 89 00 C3";
	private const string HudAreaNamePattern = "56 57 48 83 EC 38 48 89 CF 48 8D 05 ?? ?? ?? ?? 48 8D 0D ?? ?? ?? ?? 48 89 05 ?? ?? ?? ?? E8 FD 1A 00 00 B9 D0 04 00 00";
	private const string StoryProgressPattern = "C5 FA 11 05 ?? ?? ?? ?? C5 FA 10 05 ?? ?? ?? ?? E8 ?? ?? ?? ?? 84 C0 74 34 48 8D 0D";

	// Runner main-module AOB for live pipeline compilation & cache loading counters
	private const string RunnerPipelinePattern = "48 8B 05 ?? ?? ?? ?? 48 8B 0D ?? ?? ?? ?? 45 31 E4 48 89 5D ?? 48 29 D9 BB 00 00 00 00 48 0F 43 D9 48 89 5D ?? 48 8B 15 ?? ?? ?? ?? 48 8B 0D ?? ?? ?? ??";

	// Native presence template hashes
	private const uint TplIdle = 0x97873D2Fu;
	private const uint TplAmbient = 0x547C25E9u;
	private const uint TplActivity = 0x7C0EA085u;
	private const uint TplStoryChapter = 0x89102050u;
	private const uint TplStory = 0x2132CDC0u;
	private const uint TplWanted = 0x69695AF6u;
	private const uint TplMenu = 0x4FA8C8C7u;

	// Native presence attribute keys
	private const uint AttrActivity = 0xD983A829u;
	private const uint AttrRegion = 0x1942DD0Eu;
	private const uint AttrCharacter = 0x133D3539u;
	private const uint AttrChapter = 0x8141E5E4u;

	// Mode hashes
	private const uint ModeFreeRoam = 0x33A3E7B4u;
	private const uint ModeStory = 0x82C5A360u;

	// Chapter hashes (Chapter 1..5; 0 inside StoryChapter indicates Prologue)
	private const uint Chapter1 = 0x1136626Eu;
	private const uint Chapter2 = 0xFF7D3EFCu;
	private const uint Chapter3 = 0xEEAA9D57u;
	private const uint Chapter4 = 0xDCC7F992u;
	private const uint Chapter5 = 0xCA1CD43Cu;

	// Activity hashes
	private const uint ActivityRacing = 0xBB9E9DC9u;
	private const uint ActivityShopping = 0x7D797E4Au;

	// Ped hashes
	private const uint PedJasonAndLucia = 0x0AF1033Cu;
	private const uint PedJason = 0xBE28B65Eu;
	private const uint PedLucia = 0x188B78E7u;

	// RadioStationManager, SwissTable & audRadioStation offsets
	private const ulong OffRadioActiveVehicleStation = 0xF60;
	private const ulong OffRadioActiveVehiclePlayer = 0xF80;
	private const ulong OffRadioVehicleStateId = 0xFBC;
	private const ulong OffRadioVehiclePlayingFlag = 0x1000;
	private const ulong OffRadioBucketsCount = 0xFA0;
	private const ulong OffRadioBucketsPtr = 0xFA8;
	private const ulong OffEmitterActiveStation = 0x1C0;
	private const ulong OffEmitterIsPlaying = 0x3D7;
	private const ulong OffStationTrackListCount = 0x14;
	private const ulong OffStationTrackListsPtr = 0x18;
	private const ulong OffStationMetadataPtr = 0x360;
	private const ulong OffStationMetadataHash = 0x08;
	private const ulong OffTrackListState = 0x54;
	private const ulong OffTrackListType = 0x90;
	private const ulong OffTrackListInfoPtr = 0xC0;
	private const ulong OffTrackInfoId = 0x04;
	private const ulong OffEntityMgrLocalSlot = 0x20;
	private const ulong OffLocalSlotKey = 0x60;

	private const uint CustomRadioHashMin = 0xBEBE3000u;
	private const uint CustomRadioHashMax = 0xBEBE3FFFu;

	private const ulong SecondaryMissionSlotDelta = 0x18;

	public sealed class LocalizedLabel
	{
		public string En { get; }
		public string Pt { get; }

		public LocalizedLabel(string en, string pt = null)
		{
			En = en;
			Pt = string.IsNullOrWhiteSpace(pt) ? en : pt;
		}

		public string Get(bool isPt) => isPt ? Pt : En;
	}

	private sealed class RadioPlaybackInfo
	{
		public string StationName { get; set; }
		public string SongTitle { get; set; }
		public string ArtistName { get; set; }
		public string FormattedTrack { get; set; }
		public bool IsCustomRadio { get; set; }
	}

	private struct CTextTableEntry
	{
		public uint BucketCount;
		public ulong BucketsPtr;
	}

	// Host integrators can populate these hash catalogs at startup; RegionCatalog ships
	// with the 10 known regions and learns any other region name from the text tables.
	public static readonly Dictionary<uint, string> CharacterCatalog = new Dictionary<uint, string>();
	public static readonly Dictionary<uint, string> RegionCatalog = new Dictionary<uint, string>
	{
		{ 0x62E1DE69u, "Ambrosia" },
		{ 0xDAFE95F8u, "Gellhorn" },
		{ 0x79434940u, "Grassrivers" },
		{ 0xB6A97EF1u, "Hamlet" },
		{ 0x4C5485C1u, "Leonida Keys" },
		{ 0x5E013A3Eu, "Mount Kalaga" },
		{ 0x0431EDA3u, "Port Gellhorn" },
		{ 0x39F7C4BBu, "Vice Beach" },
		{ 0xC78CFABCu, "Vice City" },
		{ 0xA524599Bu, "Watson Bay" }
	};
	public static readonly Dictionary<uint, string> RadioStationCatalog = new Dictionary<uint, string>();
	public static readonly Dictionary<uint, LocalizedLabel> MissionCatalog = new Dictionary<uint, LocalizedLabel>();

	private static int cachedProcessId;
	private static ulong cachedRpBlockAddr;
	private static ulong cachedRadioMgrPtrAddr;
	private static ulong cachedEntityMgrPtrAddr;
	private static ulong cachedMissionContentIdAddr;
	private static ulong cachedStoryProgressAddr;
	private static ulong cachedMissionPlaythroughAddr;
	private static bool scannedRunnerPipelines;
	private static ulong cachedPipelineRemainingAddr;
	private static ulong cachedPipelineDoneAddr;
	private static ulong cachedPipelineCompiledAddr;
	private static ulong cachedPipelineCachedAddr;
	private static ulong pipelineBatchBaseline;
	private static ulong pipelineCompiledBaseline;
	private static ulong pipelineCachedBaseline;
	private static string cachedRunnerLogsDir;
	private static DateTime nextRunnerLogsRetryUtc;
	private static DateTime nextRunnerLogPollUtc = DateTime.MinValue;
	private static bool cachedLogCompiling;
	private static bool cachedLogLoadingCache;
	private static ulong cachedLogDone;
	private static ulong cachedLogRemaining;
	private static ulong cachedLogTotal;
	private static ulong prevLogMade;
	private static ulong prevLogLoaded;
	private static bool hasPrevLogCounts;
	private static DateTime nextScanUtc = DateTime.MinValue;
	private static ulong cachedActiveMissionBaseAddr;
	private static ulong cachedCTextPoolAddr;
	private static ulong cachedInteriorPlaceHashAddr;
	private static ulong cachedHudAreaHashAddr;
	private static readonly Dictionary<uint, string> CTextCache = new Dictionary<uint, string>();
	private static readonly List<CTextTableEntry> CTextTables = new List<CTextTableEntry>();
	private static DateTime nextCTextPoolRefreshUtc = DateTime.MinValue;
	private static DateTime nextCustomRadioLogPollUtc = DateTime.MinValue;
	private static string cachedCustomRadioStation;
	private static string cachedCustomRadioTrack;
	private static bool cachedCustomRadioPlaying;
	private static string lastKnownOutsideArea;
	private static string lastKnownOutsideRegion;
	private static DateTime nextRunnerPipelineScanUtc = DateTime.MinValue;

	private static readonly Regex LogCompiledRegex = new Regex(
		@"pipelines\s+compiled\s+(\d+)\s+of\s+(\d+):.*?(\d+)\s+made,\s+(\d+)\s+loaded",
		RegexOptions.Compiled | RegexOptions.IgnoreCase);
	private static readonly Regex LogMappedAtRegex = new Regex(
		@"mapped\s+at\s+0x([0-9A-Fa-f]{8,16})",
		RegexOptions.Compiled | RegexOptions.IgnoreCase);

	private enum CompileKind
	{
		None = 0,
		CompilingPipelines = 1,
		LoadingPipelines = 2,
		CompilingShaders = 3,
		PreparingTextures = 4
	}

	private static readonly Regex CustomRadioTunedRegex = new Regex(
		@"custom-radio:\s*tuned to \[([^\]]+)\]",
		RegexOptions.Compiled | RegexOptions.IgnoreCase);
	private static readonly Regex CustomRadioNowPlayingRegex = new Regex(
		@"custom-radio spotify:\s*now playing \[([^\]]+)\]",
		RegexOptions.Compiled | RegexOptions.IgnoreCase);
	private static readonly Regex HostPipelineBeingMadeRegex = new Regex(
		@"without\s+a\s+host\s+pipeline\s+\((\d+)\s+being\s+made\)",
		RegexOptions.Compiled | RegexOptions.IgnoreCase);
	private static readonly Regex VodkaShaderProgressRegex = new Regex(
		@"(?:\[stdout\]\s*)?PROGRESS\s+(\d+)\s*/\s*(\d+)",
		RegexOptions.Compiled | RegexOptions.IgnoreCase);
	private static readonly Regex ShaderTranslatedProgressRegex = new Regex(
		@"(\d+)\s+translated\s+of\s+(\d+)",
		RegexOptions.Compiled | RegexOptions.IgnoreCase);
	private static readonly Regex GenericRatioProgressRegex = new Regex(
		@"(\d{1,3}(?:[.,]\d{3})+|\d+)\s*(?:/|\bof\b|\bde\b)\s*(\d{1,3}(?:[.,]\d{3})+|\d+)",
		RegexOptions.Compiled | RegexOptions.IgnoreCase);

	public static bool Read(IMemoryAccessor mem, PresenceSnapshot snap, string lang = "en")
	{
		if (mem == null || !mem.IsAttached || snap == null)
		{
			return false;
		}

		Process proc = mem.AttachedProcess;
		if (proc == null)
		{
			return false;
		}

		try
		{
			int pid = proc.Id;
			if (pid != cachedProcessId)
			{
				Reset();
				cachedProcessId = pid;
			}

			if (!scannedRunnerPipelines)
			{
				ScanRunnerPipelineSignatures(mem, proc);
			}

			if (cachedRpBlockAddr == 0 && DateTime.UtcNow >= nextScanUtc)
			{
				ScanGuestSignatures(mem, proc);
			}

			bool isPt = !string.IsNullOrEmpty(lang) && lang.StartsWith("pt", StringComparison.OrdinalIgnoreCase);
			bool isCompilingPipelines = TryReadPipelineProgress(mem, proc, out ulong pipeDone, out ulong pipeRemaining, out ulong pipeTotal, out CompileKind compileKind);

			if (cachedRpBlockAddr == 0)
			{
				return isCompilingPipelines && SetCompilingPipelines(snap, pipeDone, pipeRemaining, pipeTotal, compileKind, isPt);
			}

			if (!mem.TryReadBytes(cachedRpBlockAddr, 0x44, out byte[] rpBytes) || rpBytes == null || rpBytes.Length < 0x14)
			{
				return isCompilingPipelines && SetCompilingPipelines(snap, pipeDone, pipeRemaining, pipeTotal, compileKind, isPt);
			}

			uint templateHash = BitConverter.ToUInt32(rpBytes, 0x00);
			uint modeHash = BitConverter.ToUInt32(rpBytes, 0x08);
			uint attrCount = BitConverter.ToUInt32(rpBytes, 0x10);

			if (isCompilingPipelines && (templateHash == 0 || templateHash == TplMenu || templateHash == TplIdle))
			{
				return SetCompilingPipelines(snap, pipeDone, pipeRemaining, pipeTotal, compileKind, isPt);
			}

			if (templateHash == 0 && modeHash == 0)
			{
				return SetMenuState(snap, TplMenu, isPt);
			}

			uint activityHash = 0;
			uint regionHash = 0;
			uint characterHash = 0;
			uint chapterHash = 0;

			int safeCount = (int)Math.Min(attrCount, 6u);
			for (int i = 0; i < safeCount; i++)
			{
				int entryOff = 0x14 + (i * 8);
				if (entryOff + 8 > rpBytes.Length)
				{
					break;
				}

				uint attrKey = BitConverter.ToUInt32(rpBytes, entryOff);
				uint attrVal = BitConverter.ToUInt32(rpBytes, entryOff + 4);
				switch (attrKey)
				{
					case AttrActivity: activityHash = attrVal; break;
					case AttrRegion: regionHash = attrVal; break;
					case AttrCharacter: characterHash = attrVal; break;
					case AttrChapter: chapterHash = attrVal; break;
				}
			}

			string character = characterHash != 0 && CharacterCatalog.TryGetValue(characterHash, out string chName)
				? chName
				: ResolveCharacter(characterHash);
			string regionName = ResolveRegion(mem, regionHash);
			int chapterNum = ResolveChapterNumber(chapterHash);
			string chapterLabel = chapterNum > 0
				? (isPt ? $"Capítulo {chapterNum}" : $"Chapter {chapterNum}")
				: (templateHash == TplStoryChapter ? (isPt ? "Prólogo" : "Prologue") : null);
			string modeLabel = ResolveMode(modeHash, isPt);
			string activityLabel = ResolveActivity(mem, activityHash, isPt);
			TryReadDynamicLocation(mem, regionName, out string interiorName, out string hudAreaName, out string shortLocation, out string formattedLocation, isPt);
			RadioPlaybackInfo radioInfo = ReadCurrentRadioInfo(mem, proc, out uint radioHash);
			string radioStation = radioInfo?.StationName;
			bool isStoryTemplate = templateHash == TplStory || templateHash == TplStoryChapter;
			bool hasActiveMission = TryReadActiveMission(mem, out uint missionHash, out string missionName, out bool isRandomEvent, isPt, isStoryTemplate);

			bool hasLiveWorldState = !string.IsNullOrWhiteSpace(formattedLocation)
				|| !string.IsNullOrWhiteSpace(interiorName)
				|| !string.IsNullOrWhiteSpace(hudAreaName)
				|| (hasActiveMission && !string.IsNullOrWhiteSpace(missionName))
				|| radioInfo != null;

			if ((templateHash == TplMenu || templateHash == TplIdle) && !hasLiveWorldState)
			{
				return SetMenuState(snap, templateHash, isPt, chapterLabel);
			}

			bool isWanted = templateHash == TplWanted;

			string line1;
			var statusParts = new List<string>(3);

			if (hasActiveMission || isStoryTemplate)
			{
				if (!string.IsNullOrWhiteSpace(missionName))
				{
					line1 = isPt ? $"Missão: {missionName}" : $"Mission: {missionName}";
				}
				else if (!string.IsNullOrWhiteSpace(chapterLabel))
				{
					line1 = isPt ? $"{chapterLabel} · História" : $"{chapterLabel} · Story";
				}
				else
				{
					line1 = isPt ? "Missão da História" : "Story Mission";
				}

				if (isWanted)
				{
					line1 += isPt ? " · Procurado" : " · Wanted";
				}

				if (!string.IsNullOrWhiteSpace(missionName) && !string.IsNullOrWhiteSpace(chapterLabel))
				{
					statusParts.Add(chapterLabel);
				}

				if (!string.IsNullOrWhiteSpace(character))
				{
					statusParts.Add(character);
				}

				if (!string.IsNullOrWhiteSpace(regionName))
				{
					statusParts.Add(regionName);
				}
			}
			else if (isRandomEvent)
			{
				string eventLabel = isPt ? "Evento Aleatório" : "Random Event";
				string eventLoc = !string.IsNullOrWhiteSpace(shortLocation) ? shortLocation : regionName;
				line1 = !string.IsNullOrWhiteSpace(eventLoc) ? $"{eventLabel} · {eventLoc}" : eventLabel;

				if (!string.IsNullOrWhiteSpace(chapterLabel))
				{
					statusParts.Add(chapterLabel);
				}

				if (!string.IsNullOrWhiteSpace(character))
				{
					statusParts.Add(character);
				}
			}
			else if (isWanted)
			{
				string wantedText = isPt ? "Procurado pela Polícia" : "Wanted by Police";
				string wantedLoc = !string.IsNullOrWhiteSpace(shortLocation) ? shortLocation : regionName;
				line1 = !string.IsNullOrWhiteSpace(wantedLoc) ? $"{wantedText} · {wantedLoc}" : wantedText;

				if (!string.IsNullOrWhiteSpace(chapterLabel))
				{
					statusParts.Add(chapterLabel);
				}

				if (!string.IsNullOrWhiteSpace(character))
				{
					statusParts.Add(character);
				}
			}
			else if (templateHash == TplActivity && !string.IsNullOrWhiteSpace(activityLabel))
			{
				string actLoc = !string.IsNullOrWhiteSpace(shortLocation) ? shortLocation : regionName;
				line1 = !string.IsNullOrWhiteSpace(actLoc) ? $"{activityLabel} · {actLoc}" : activityLabel;

				if (!string.IsNullOrWhiteSpace(chapterLabel))
				{
					statusParts.Add(chapterLabel);
				}

				if (!string.IsNullOrWhiteSpace(character))
				{
					statusParts.Add(character);
				}
			}
			else
			{
				if (!string.IsNullOrWhiteSpace(formattedLocation))
				{
					line1 = formattedLocation;
				}
				else
				{
					string exploring = isPt ? "Explorando" : "Exploring";
					line1 = !string.IsNullOrWhiteSpace(regionName) ? $"{exploring} {regionName}" : (isPt ? "Modo Livre" : "Free Roam");
				}

				if (!string.IsNullOrWhiteSpace(chapterLabel))
				{
					statusParts.Add(chapterLabel);
				}

				if (!string.IsNullOrWhiteSpace(character))
				{
					statusParts.Add(character);
				}

				if (!string.IsNullOrWhiteSpace(modeLabel))
				{
					statusParts.Add(modeLabel);
				}
			}

			string statusLine = statusParts.Count > 0 ? string.Join(" · ", statusParts) : null;
			bool suppressRadio = hasActiveMission || isStoryTemplate;
			string radioLine = suppressRadio ? null : BuildRadioLine(radioInfo);
			string line2 = !string.IsNullOrWhiteSpace(radioLine) ? radioLine : statusLine;

			var tooltipParts = new List<string>(4);
			if (!string.IsNullOrWhiteSpace(chapterLabel))
			{
				tooltipParts.Add(chapterLabel);
			}
			if (!string.IsNullOrWhiteSpace(regionName))
			{
				tooltipParts.Add(regionName);
			}
			if (!string.IsNullOrWhiteSpace(radioLine))
			{
				tooltipParts.Add(radioLine);
			}
			else if (!string.IsNullOrWhiteSpace(modeLabel))
			{
				tooltipParts.Add(modeLabel);
			}

			snap.Details = TrimDiscordLine(line1);
			snap.State = TrimDiscordLine(line2);
			snap.LargeImageText = TrimDiscordLine(tooltipParts.Count > 0 ? string.Join(" · ", tooltipParts) : CanonicalGameName);

			snap.Set("character", character ?? "");
			snap.Set("chapter", chapterLabel ?? "");
			snap.Set("location", !string.IsNullOrWhiteSpace(shortLocation) ? shortLocation : (!string.IsNullOrWhiteSpace(regionName) ? regionName : "Leonida"));
			snap.Set("region", regionName ?? "");
			snap.Set("region_hash", regionHash != 0 ? $"0x{regionHash:X8}" : "");
			snap.Set("mode", modeLabel ?? "");
			snap.Set("radio", radioStation ?? "");
			snap.Set("radio_hash", radioHash != 0 ? $"0x{radioHash:X8}" : "");
			snap.Set("song", radioInfo?.SongTitle ?? "");
			snap.Set("artist", radioInfo?.ArtistName ?? "");
			snap.Set("track", radioInfo?.FormattedTrack ?? "");
			snap.Set("mission", missionName ?? "");
			snap.Set("mission_hash", missionHash != 0 ? $"0x{missionHash:X8}" : "");
			snap.Set("wanted", isWanted ? "1" : "0");
            if (TryReadStoryProgress(mem, out float progress))
            {
                snap.Set("story_progress", progress.ToString("0.0", CultureInfo.InvariantCulture) + "%");
            }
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
		cachedRpBlockAddr = 0;
		cachedRadioMgrPtrAddr = 0;
		cachedEntityMgrPtrAddr = 0;
		cachedMissionContentIdAddr = 0;
		cachedStoryProgressAddr = 0;
		cachedMissionPlaythroughAddr = 0;
		scannedRunnerPipelines = false;
		cachedPipelineRemainingAddr = 0;
		cachedPipelineDoneAddr = 0;
		cachedPipelineCompiledAddr = 0;
		cachedPipelineCachedAddr = 0;
		pipelineBatchBaseline = 0;
		pipelineCompiledBaseline = 0;
		pipelineCachedBaseline = 0;
		cachedRunnerLogsDir = null;
		nextRunnerLogsRetryUtc = DateTime.MinValue;
		nextRunnerLogPollUtc = DateTime.MinValue;
		cachedLogCompiling = false;
		cachedLogLoadingCache = false;
		cachedLogDone = 0;
		cachedLogRemaining = 0;
		cachedLogTotal = 0;
		prevLogMade = 0;
		prevLogLoaded = 0;
		hasPrevLogCounts = false;
		nextScanUtc = DateTime.MinValue;
		cachedActiveMissionBaseAddr = 0;
		cachedCTextPoolAddr = 0;
		cachedInteriorPlaceHashAddr = 0;
		cachedHudAreaHashAddr = 0;
		CTextCache.Clear();
		CTextTables.Clear();
		nextCTextPoolRefreshUtc = DateTime.MinValue;
		nextCustomRadioLogPollUtc = DateTime.MinValue;
		cachedCustomRadioStation = null;
		cachedCustomRadioTrack = null;
		cachedCustomRadioPlaying = false;
		lastKnownOutsideArea = null;
		lastKnownOutsideRegion = null;
		nextRunnerPipelineScanUtc = DateTime.MinValue;
	}

	private static bool SetMenuState(PresenceSnapshot snap, uint templateHash, bool isPt, string chapterLabel = null)
	{
		snap.Details = templateHash == TplIdle
			? (isPt ? "Ocioso" : "Idle")
			: (isPt ? "No Menu" : "In Menu");
		snap.State = !string.IsNullOrWhiteSpace(chapterLabel) ? chapterLabel : null;
		return true;
	}

	private static bool SetCompilingPipelines(PresenceSnapshot snap, ulong done, ulong remaining, ulong total, CompileKind kind, bool isPt)
	{
		CultureInfo culture = isPt ? CultureInfo.GetCultureInfo("pt-BR") : CultureInfo.InvariantCulture;
		string doneStr = done.ToString("N0", culture);
		string totalStr = total.ToString("N0", culture);
		string remStr = remaining.ToString("N0", culture);
		int pct = total > 0 ? (int)Math.Min(100UL, (done * 100UL) / total) : 0;

		string label;
		string modeTag;
		switch (kind)
		{
			case CompileKind.CompilingShaders:
				label = isPt ? "Compilando shaders" : "Compiling shaders";
				modeTag = "shaders";
				break;
			case CompileKind.LoadingPipelines:
				label = isPt ? "Carregando pipelines" : "Loading pipelines";
				modeTag = "cache";
				break;
			case CompileKind.PreparingTextures:
				label = isPt ? "Preparando texturas" : "Preparing textures";
				modeTag = "textures";
				break;
			default:
				label = isPt ? "Compilando pipelines" : "Compiling pipelines";
				modeTag = "compile";
				break;
		}

		snap.Details = total > 0 ? $"{label}: {doneStr} / {totalStr}" : $"{label}...";
		snap.State = total > 0 ? (isPt ? $"Faltam {remStr} ({pct}%)" : $"{remStr} remaining ({pct}%)") : null;
		snap.LargeImageText = !string.IsNullOrWhiteSpace(snap.State) ? $"{snap.Details} · {snap.State}" : snap.Details;
		snap.Set("pipelines_done", done);
		snap.Set("pipelines_remaining", remaining);
		snap.Set("pipelines_total", total);
		snap.Set("pipelines_pct", pct);
		snap.Set("pipelines_mode", modeTag);
		return true;
	}
	private static void ScanRunnerPipelineSignatures(IMemoryAccessor mem, Process proc)
	{
		if (DateTime.UtcNow < nextRunnerPipelineScanUtc)
		{
			return;
		}

		nextRunnerPipelineScanUtc = DateTime.UtcNow.AddSeconds(5);

		ulong match = 0;
		if (TryGetMainModuleBounds(proc, out ulong mainBase, out int mainSize))
		{
			ulong scanLen = (ulong)Math.Min(mainSize, 24 * 1024 * 1024);
			match = FindSignatureInRange(mem, mainBase, scanLen, RunnerPipelinePattern);
		}

		if (match == 0 && proc != null)
		{
			IntPtr hProc = Wow64MemoryHelper.OpenProcess(0x0410, false, proc.Id);
			if (hProc != IntPtr.Zero && hProc != new IntPtr(-1))
			{
				try
				{
					foreach (string modName in Wow64MemoryHelper.Get64BitModuleNames(hProc))
					{
						if (string.IsNullOrWhiteSpace(modName)
							|| !modName.StartsWith("larp_runtime", StringComparison.OrdinalIgnoreCase)
							|| !modName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
						{
							continue;
						}

						if (Wow64MemoryHelper.Get64BitModuleByName(hProc, modName, out ulong modBase, out int modSize, out _)
							&& modBase != 0 && modSize > 0)
						{
							ulong modScanLen = (ulong)Math.Min(modSize, 24 * 1024 * 1024);
							match = FindSignatureInRange(mem, modBase, modScanLen, RunnerPipelinePattern);
							if (match != 0)
							{
								break;
							}
						}
					}
				}
				finally
				{
					Wow64MemoryHelper.CloseHandle(hProc);
				}
			}
		}

		if (match == 0)
		{
			return;
		}

		if (TryReadValue(mem, match + 3, out int remDisp) && TryReadValue(mem, match + 10, out int doneDisp))
		{
			cachedPipelineRemainingAddr = (ulong)((long)(match + 7) + remDisp);
			cachedPipelineDoneAddr = (ulong)((long)(match + 14) + doneDisp);

			if (TryReadValue(mem, match + 40, out int compDisp) && TryReadValue(mem, match + 47, out int cacheDisp))
			{
				cachedPipelineCompiledAddr = (ulong)((long)(match + 44) + compDisp);
				cachedPipelineCachedAddr = (ulong)((long)(match + 51) + cacheDisp);
			}

			if (cachedPipelineRemainingAddr != 0 && cachedPipelineDoneAddr != 0)
			{
				scannedRunnerPipelines = true;
			}
		}
	}

	private static void ResetRunnerPipelineAddresses()
	{
		scannedRunnerPipelines = false;
		cachedPipelineRemainingAddr = 0;
		cachedPipelineDoneAddr = 0;
		cachedPipelineCompiledAddr = 0;
		cachedPipelineCachedAddr = 0;
		pipelineBatchBaseline = 0;
		pipelineCompiledBaseline = 0;
		pipelineCachedBaseline = 0;
		nextRunnerPipelineScanUtc = DateTime.UtcNow.AddSeconds(2);
	}
	private static void ScanGuestSignatures(IMemoryAccessor mem, Process proc)
	{
		nextScanUtc = DateTime.UtcNow.AddSeconds(5);

		if (!TryFindGuestImage(proc, out ulong modBase, out int modSize, out List<SectionInfo> sections))
		{
			return;
		}

		ulong scanStart = modBase;
		ulong scanLen = Math.Min((ulong)modSize, FallbackTextScanBytes);
		foreach (SectionInfo sec in sections)
		{
			if (string.Equals(sec.Name, ".text", StringComparison.OrdinalIgnoreCase) && sec.VirtualSize > 0)
			{
				scanStart = sec.VirtualAddress;
				scanLen = sec.VirtualSize;
				break;
			}
		}

		ulong rpMatch = FindSignatureInRange(mem, scanStart, scanLen, RpBlockPattern);
		if (rpMatch != 0 && TryReadValue(mem, rpMatch + 39, out int rpDisp))
		{
			ulong entriesAddr = (ulong)((long)(rpMatch + 43) + rpDisp);
			if (entriesAddr > 0x14)
			{
				cachedRpBlockAddr = entriesAddr - 0x14;
			}
		}

		if (cachedRpBlockAddr == 0)
		{
			return;
		}

		ulong radioMatch = FindSignatureInRange(mem, scanStart, scanLen, RadioManagerPattern);
		if (radioMatch != 0 && TryReadValue(mem, radioMatch + 6, out int radioDisp))
		{
			cachedRadioMgrPtrAddr = (ulong)((long)(radioMatch + 10) + radioDisp);
		}

		ulong emitterMatch = FindSignatureInRange(mem, scanStart, scanLen, RadioEmitterPattern);
		if (emitterMatch != 0 && TryReadValue(mem, emitterMatch + 0x4B, out int entDisp))
		{
			cachedEntityMgrPtrAddr = (ulong)((long)(emitterMatch + 0x4F) + entDisp);
		}

		ulong missionMatch = FindSignatureInRange(mem, scanStart, scanLen, MissionBlockPattern);
		if (missionMatch != 0
			&& TryReadValue(mem, missionMatch + 3, out int playDisp)
			&& TryReadValue(mem, missionMatch + 10, out int contentDisp))
		{
			cachedMissionPlaythroughAddr = (ulong)((long)(missionMatch + 7) + playDisp);
			cachedMissionContentIdAddr = (ulong)((long)(missionMatch + 14) + contentDisp);
		}

		ulong progressMatch = FindSignatureInRange(mem, scanStart, scanLen, StoryProgressPattern);
        if (progressMatch != 0 && TryReadValue(mem, progressMatch + 4, out int progressDisplacement))
        {
            long address = (long)(progressMatch + 8) + progressDisplacement;
            if (address >= (long)modBase && (ulong)address - modBase <= (ulong)modSize - sizeof(float))
                cachedStoryProgressAddr = (ulong)address;
        }

        ulong activeMissionMatch = FindSignatureInRange(mem, scanStart, scanLen, ActiveMissionPattern);
		if (activeMissionMatch != 0 && TryReadValue(mem, activeMissionMatch + 36, out int amDisp))
		{
			cachedActiveMissionBaseAddr = (ulong)((long)(activeMissionMatch + 40) + amDisp);
		}

		ulong ctextMatch = FindSignatureInRange(mem, scanStart, scanLen, CTextPoolPattern);
		if (ctextMatch != 0 && TryReadValue(mem, ctextMatch + 10, out int ctDisp))
		{
			cachedCTextPoolAddr = (ulong)((long)(ctextMatch + 14) + ctDisp);
		}

		ulong interiorMatch = FindSignatureInRange(mem, scanStart, scanLen, InteriorPlacePattern);
		if (interiorMatch != 0 && TryReadValue(mem, interiorMatch + 10, out int intDisp))
		{
			cachedInteriorPlaceHashAddr = (ulong)((long)(interiorMatch + 14) + intDisp);
		}

		ulong hudAreaMatch = FindSignatureInRange(mem, scanStart, scanLen, HudAreaNamePattern);
		if (hudAreaMatch != 0 && TryReadValue(mem, hudAreaMatch + 19, out int hudDisp))
		{
			ulong hudMgrBase = (ulong)((long)(hudAreaMatch + 23) + hudDisp);
			cachedHudAreaHashAddr = hudMgrBase + 0x2B0UL;
		}
	}
    private static bool TryReadStoryProgress(IMemoryAccessor mem, out float percent)
    {
        percent = 0;
        if (cachedStoryProgressAddr == 0 ||
            !TryReadValue(mem, cachedStoryProgressAddr, out float value) ||
            float.IsNaN(value) || float.IsInfinity(value) || value < 0 || value > 100.5f)
            return false;

        percent = Math.Min(100f, value);
        return true;
    }

    [DataContract]
    private sealed class PrewarmProgress
    {
        [DataMember(Name = "pid")] public int ProcessId { get; set; }
        [DataMember(Name = "phase")] public string Phase { get; set; }
        [DataMember(Name = "message")] public string Message { get; set; }
        [DataMember(Name = "done")] public ulong Done { get; set; }
        [DataMember(Name = "total")] public ulong Total { get; set; }
    }

    private static bool TryReadPrewarmProgress(Process proc, out ulong done, out ulong remaining, out ulong total, out CompileKind kind)
    {
        done = remaining = total = 0;
        kind = CompileKind.None;
        string logsDir = GetRunnerLogsDirectory(proc, IntPtr.Zero);
        if (string.IsNullOrWhiteSpace(logsDir)) return false;

        try
        {
            string path = Path.Combine(logsDir, "prewarm-progress.json");
            if (!File.Exists(path)) return false;
            DateTime writeUtc = File.GetLastWriteTimeUtc(path);
            DateTime now = DateTime.UtcNow;
            if (writeUtc > now.AddSeconds(5) || now - writeUtc > TimeSpan.FromSeconds(25) ||
                (proc != null && writeUtc < proc.StartTime.ToUniversalTime().AddSeconds(-5))) return false;

            string json = ReadFileSliceShared(path, fromEnd: false, maxBytes: 4096);
            var progress = JsonHelper.Deserialize<PrewarmProgress>(json);
            if (progress == null || (proc != null && progress.ProcessId > 0 && progress.ProcessId != proc.Id && !IsPidInSameRunnerDirectory(progress.ProcessId, logsDir)))
                return false;

            string phase = progress.Phase ?? "";
            string message = progress.Message ?? "";
            if (progress.Total > 5000000 || progress.Done > 5000000 ||
                (progress.Total > 0 && progress.Done >= progress.Total)) return false;

            if (phase.IndexOf("cache", StringComparison.OrdinalIgnoreCase) >= 0 ||
                phase.IndexOf("load", StringComparison.OrdinalIgnoreCase) >= 0)
                kind = CompileKind.LoadingPipelines;
            else if (phase.IndexOf("warm", StringComparison.OrdinalIgnoreCase) >= 0 ||
                phase.IndexOf("shader", StringComparison.OrdinalIgnoreCase) >= 0 ||
                message.IndexOf("warming", StringComparison.OrdinalIgnoreCase) >= 0 ||
                message.IndexOf("shader", StringComparison.OrdinalIgnoreCase) >= 0)
                kind = CompileKind.CompilingShaders;
            else if (phase.IndexOf("texture", StringComparison.OrdinalIgnoreCase) >= 0 ||
                phase.IndexOf("bake", StringComparison.OrdinalIgnoreCase) >= 0 ||
                message.IndexOf("texture", StringComparison.OrdinalIgnoreCase) >= 0 ||
                message.IndexOf("textura", StringComparison.OrdinalIgnoreCase) >= 0)
                kind = CompileKind.PreparingTextures;
            else if (phase.IndexOf("pipeline", StringComparison.OrdinalIgnoreCase) >= 0 ||
                message.IndexOf("pipeline", StringComparison.OrdinalIgnoreCase) >= 0)
                kind = CompileKind.CompilingPipelines;
            else
                return false;

            done = progress.Done;
            total = progress.Total;
            remaining = total > done ? total - done : 0;
            return true;
        }
        catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException ||
            ex is SerializationException || ex is InvalidOperationException || ex is ArgumentException)
        {
            return false;
        }
    }

	private static bool TryReadPipelineProgress(IMemoryAccessor mem, Process proc, out ulong done, out ulong remaining, out ulong total, out CompileKind kind)
	{
		done = 0;
		remaining = 0;
		total = 0;
		kind = CompileKind.None;

		if (TryReadPrewarmProgress(proc, out done, out remaining, out total, out kind))
			return true;

		if (TryReadPrepareLogShaderProgress(proc, out done, out remaining, out total))
		{
			kind = CompileKind.CompilingShaders;
			return true;
		}

		if (TryReadLauncherLogProgress(proc, out done, out remaining, out total, out kind))
		{
			return true;
		}

		if (cachedPipelineRemainingAddr != 0 && cachedPipelineDoneAddr != 0)
		{
			if (!TryReadValue(mem, cachedPipelineRemainingAddr, out ulong rawRemaining)
				|| !TryReadValue(mem, cachedPipelineDoneAddr, out ulong rawDone)
				|| rawRemaining > 5_000_000UL
				|| rawDone > 5_000_000UL)
			{
				ResetRunnerPipelineAddresses();
			}
			else
			{
				ulong rawCompiled = 0;
				ulong rawCached = 0;
				if (cachedPipelineCompiledAddr != 0 && cachedPipelineCachedAddr != 0)
				{
					TryReadValue(mem, cachedPipelineCompiledAddr, out rawCompiled);
					TryReadValue(mem, cachedPipelineCachedAddr, out rawCached);
				}

				if (rawRemaining == 0)
				{
					pipelineBatchBaseline = rawDone;
					pipelineCompiledBaseline = rawCompiled;
					pipelineCachedBaseline = rawCached;
				}
				else
				{
					if (rawDone < pipelineBatchBaseline)
					{
						pipelineBatchBaseline = 0;
						pipelineCompiledBaseline = 0;
						pipelineCachedBaseline = 0;
					}

					done = rawDone - pipelineBatchBaseline;
					remaining = rawRemaining;
					total = done + remaining;

					ulong deltaCompiled = rawCompiled >= pipelineCompiledBaseline ? rawCompiled - pipelineCompiledBaseline : rawCompiled;
					ulong deltaCached = rawCached >= pipelineCachedBaseline ? rawCached - pipelineCachedBaseline : rawCached;
					bool loadingCache = deltaCached > 0 && deltaCached >= deltaCompiled;

					if (total >= 10UL)
					{
						kind = IsWindowTitleShaderMode(proc)
							? CompileKind.CompilingShaders
							: (loadingCache ? CompileKind.LoadingPipelines : CompileKind.CompilingPipelines);
						return true;
					}
				}
			}
		}

		return TryReadFallbackCompileProgress(proc, out done, out remaining, out total, out kind);
	}

	private static bool TryReadFallbackCompileProgress(Process proc, out ulong done, out ulong remaining, out ulong total, out CompileKind kind)
	{
		if (TryReadPlayLogProgress(proc, out done, out remaining, out total, out kind))
		{
			return true;
		}

		if (TryReadNativeSetupOrStartupLogProgress(proc, out done, out remaining, out total, out kind))
		{
			return true;
		}

		if (TryReadRunnerLogPipelineProgress(proc, out done, out remaining, out total, out bool isLoadingCache))
		{
			kind = isLoadingCache ? CompileKind.LoadingPipelines : CompileKind.CompilingPipelines;
			return true;
		}

		return TryReadWindowTitleCompileProgress(proc, out done, out remaining, out total, out kind);
	}

	private static bool TryReadPrepareLogShaderProgress(Process proc, out ulong done, out ulong remaining, out ulong total)
	{
		done = 0;
		remaining = 0;
		total = 0;

		string logsDir = GetRunnerLogsDirectory(proc, IntPtr.Zero);
		if (string.IsNullOrWhiteSpace(logsDir))
		{
			return false;
		}

		string prepareLogPath = Path.Combine(logsDir, "prepare.log");
		DateTime prepareWriteUtc;
		try
		{
			if (!File.Exists(prepareLogPath))
			{
				return false;
			}

			prepareWriteUtc = File.GetLastWriteTimeUtc(prepareLogPath);
			if (DateTime.UtcNow - prepareWriteUtc > TimeSpan.FromSeconds(25))
			{
				return false;
			}

			string playLogPath = Path.Combine(logsDir, "play.log");
			if (File.Exists(playLogPath))
			{
				DateTime playWriteUtc = File.GetLastWriteTimeUtc(playLogPath);
				if (playWriteUtc > prepareWriteUtc.AddSeconds(3))
				{
					return false;
				}
			}
		}
		catch
		{
			return false;
		}

		string tail = ReadFileSliceShared(prepareLogPath, fromEnd: true, maxBytes: 32768);
		if (!string.IsNullOrEmpty(tail))
		{
			if (TryParseShaderNumbers(tail, out done, out remaining, out total))
			{
				return true;
			}

			MatchCollection remMatches = HostPipelineBeingMadeRegex.Matches(tail);
			if (remMatches.Count > 0
				&& ulong.TryParse(remMatches[remMatches.Count - 1].Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out ulong parsedRem)
				&& parsedRem > 0
				&& parsedRem <= 5_000_000UL)
			{
				remaining = parsedRem;
				return true;
			}
		}

		return true;
	}

	private static bool TryReadLauncherLogProgress(Process proc, out ulong done, out ulong remaining, out ulong total, out CompileKind kind)
	{
		done = 0;
		remaining = 0;
		total = 0;
		kind = CompileKind.None;

		string logsDir = GetRunnerLogsDirectory(proc, IntPtr.Zero);
		if (string.IsNullOrWhiteSpace(logsDir))
		{
			return false;
		}

		string launcherLogPath = Path.Combine(logsDir, "launcher.log");
		try
		{
			if (!File.Exists(launcherLogPath)
				|| DateTime.UtcNow - File.GetLastWriteTimeUtc(launcherLogPath) > TimeSpan.FromSeconds(25))
			{
				return false;
			}
		}
		catch
		{
			return false;
		}

		string tail = ReadFileSliceShared(launcherLogPath, fromEnd: true, maxBytes: 32768);
		if (string.IsNullOrEmpty(tail))
		{
			return false;
		}

		MatchCollection shaderMatches = VodkaShaderProgressRegex.Matches(tail);
		MatchCollection pipeMatches = HostPipelineBeingMadeRegex.Matches(tail);

		int lastShaderPos = shaderMatches.Count > 0 ? shaderMatches[shaderMatches.Count - 1].Index : -1;
		int lastPipePos = pipeMatches.Count > 0 ? pipeMatches[pipeMatches.Count - 1].Index : -1;

		if (lastPipePos > lastShaderPos && lastPipePos >= 0)
		{
			if (ulong.TryParse(pipeMatches[pipeMatches.Count - 1].Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out ulong pipeRem)
				&& pipeRem > 0
				&& pipeRem <= 5_000_000UL)
			{
				remaining = pipeRem;
				kind = CompileKind.CompilingPipelines;
				return true;
			}

			return false;
		}

		if (lastShaderPos >= 0)
		{
			Match latest = shaderMatches[shaderMatches.Count - 1];
			if (ulong.TryParse(latest.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out done)
				&& ulong.TryParse(latest.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out total)
				&& total >= 10UL
				&& total <= 5_000_000UL
				&& done < total)
			{
				remaining = total - done;
				kind = CompileKind.CompilingShaders;
				return true;
			}
		}

		return false;
	}

	private static bool TryReadPlayLogProgress(Process proc, out ulong done, out ulong remaining, out ulong total, out CompileKind kind)
	{
		done = 0;
		remaining = 0;
		total = 0;
		kind = CompileKind.None;

		string logsDir = GetRunnerLogsDirectory(proc, IntPtr.Zero);
		if (string.IsNullOrWhiteSpace(logsDir))
		{
			return false;
		}

		string playLogPath = Path.Combine(logsDir, "play.log");
		try
		{
			if (!File.Exists(playLogPath)
				|| DateTime.UtcNow - File.GetLastWriteTimeUtc(playLogPath) > TimeSpan.FromSeconds(25))
			{
				return false;
			}
		}
		catch
		{
			return false;
		}

		string tail = ReadFileSliceShared(playLogPath, fromEnd: true, maxBytes: 32768);
		if (string.IsNullOrEmpty(tail))
		{
			return false;
		}

		MatchCollection compiledMatches = LogCompiledRegex.Matches(tail);
		if (compiledMatches.Count > 0)
		{
			Match last = compiledMatches[compiledMatches.Count - 1];
			if (ulong.TryParse(last.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out ulong parsedDone)
				&& ulong.TryParse(last.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out ulong parsedTotal)
				&& ulong.TryParse(last.Groups[3].Value, NumberStyles.None, CultureInfo.InvariantCulture, out ulong parsedMade)
				&& ulong.TryParse(last.Groups[4].Value, NumberStyles.None, CultureInfo.InvariantCulture, out ulong parsedLoaded)
				&& parsedTotal >= 10UL
				&& parsedDone < parsedTotal)
			{
				done = parsedDone;
				total = parsedTotal;
				remaining = parsedTotal - parsedDone;
				kind = parsedMade == 0 && parsedLoaded > 0 ? CompileKind.LoadingPipelines : CompileKind.CompilingPipelines;
				return true;
			}
		}

		MatchCollection hostMatches = HostPipelineBeingMadeRegex.Matches(tail);
		if (hostMatches.Count > 0)
		{
			if (ulong.TryParse(hostMatches[hostMatches.Count - 1].Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out ulong parsedRem)
				&& parsedRem > 0
				&& parsedRem <= 5_000_000UL)
			{
				remaining = parsedRem;
				kind = IsWindowTitleShaderMode(proc) ? CompileKind.CompilingShaders : CompileKind.CompilingPipelines;
				return true;
			}

			return false;
		}

		if (TryParseShaderNumbers(tail, out done, out remaining, out total))
		{
			kind = CompileKind.CompilingShaders;
			return true;
		}

		return false;
	}

	private static bool TryParseShaderNumbers(string tail, out ulong done, out ulong remaining, out ulong total)
	{
		done = 0;
		remaining = 0;
		total = 0;

		MatchCollection progressMatches = VodkaShaderProgressRegex.Matches(tail);
		if (progressMatches.Count > 0)
		{
			Match last = progressMatches[progressMatches.Count - 1];
			if (ulong.TryParse(last.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out done)
				&& ulong.TryParse(last.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out total)
				&& total >= 10UL
				&& total <= 5_000_000UL
				&& done < total)
			{
				remaining = total - done;
				return true;
			}
		}

		MatchCollection translatedMatches = ShaderTranslatedProgressRegex.Matches(tail);
		if (translatedMatches.Count > 0)
		{
			Match last = translatedMatches[translatedMatches.Count - 1];
			if (ulong.TryParse(last.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out done)
				&& ulong.TryParse(last.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out total)
				&& total >= 10UL
				&& total <= 5_000_000UL
				&& done < total)
			{
				remaining = total - done;
				return true;
			}
		}

		done = 0;
		total = 0;
		return false;
	}

	private static bool IsWindowTitleShaderMode(Process proc)
	{
		string title = TryGetMainWindowTitle(proc);
		if (string.IsNullOrWhiteSpace(title))
		{
			return false;
		}

		return title.IndexOf("shader", StringComparison.OrdinalIgnoreCase) >= 0
			&& title.IndexOf("pipeline", StringComparison.OrdinalIgnoreCase) < 0;
	}

	private static bool TryParseFormattedUlong(string raw, out ulong value)
	{
		value = 0;
		if (string.IsNullOrWhiteSpace(raw)) return false;
		return ulong.TryParse(raw.Replace(",", "").Replace(".", ""), NumberStyles.None, CultureInfo.InvariantCulture, out value);
	}

	private static bool IsPidInSameRunnerDirectory(int targetPid, string logsDir)
	{
		try
		{
			string runnerRoot = !string.IsNullOrWhiteSpace(logsDir) ? Directory.GetParent(logsDir)?.FullName : null;
			if (string.IsNullOrWhiteSpace(runnerRoot)) return false;

			string targetPath = null;
			IntPtr handle = Wow64MemoryHelper.OpenProcess(0x0410, false, targetPid);
			if (handle != IntPtr.Zero && handle != new IntPtr(-1))
			{
				try { targetPath = Wow64MemoryHelper.GetProcessImagePath(handle); }
				finally { Wow64MemoryHelper.CloseHandle(handle); }
			}
			if (string.IsNullOrWhiteSpace(targetPath))
			{
				try { using (Process other = Process.GetProcessById(targetPid)) { targetPath = other.MainModule?.FileName; } }
				catch (ArgumentException) { return true; }
				catch { return false; }
			}
			if (string.IsNullOrWhiteSpace(targetPath)) return false;

			string normRoot = runnerRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
			string targetDir = (Path.GetDirectoryName(targetPath) ?? string.Empty).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
			return targetDir.StartsWith(normRoot, StringComparison.OrdinalIgnoreCase) || normRoot.StartsWith(targetDir, StringComparison.OrdinalIgnoreCase);
		}
		catch { return false; }
	}

	private static bool TryReadNativeSetupOrStartupLogProgress(Process proc, out ulong done, out ulong remaining, out ulong total, out CompileKind kind)
	{
		done = 0; remaining = 0; total = 0; kind = CompileKind.None;
		string logsDir = GetRunnerLogsDirectory(proc, IntPtr.Zero);
		string runnerRoot = !string.IsNullOrWhiteSpace(logsDir) ? Directory.GetParent(logsDir)?.FullName : null;
		if (string.IsNullOrWhiteSpace(logsDir) && string.IsNullOrWhiteSpace(runnerRoot)) return false;

		var candidates = new List<string>(3);
		if (!string.IsNullOrWhiteSpace(logsDir))
		{
			candidates.Add(Path.Combine(logsDir, "native-setup.log"));
			candidates.Add(Path.Combine(logsDir, "larp-startup.log"));
		}
		if (!string.IsNullOrWhiteSpace(runnerRoot))
			candidates.Add(Path.Combine(runnerRoot, "larp-startup.log"));

		string newestPath = null;
		DateTime newestWriteUtc = DateTime.MinValue;
		DateTime nowUtc = DateTime.UtcNow;
		foreach (string candidate in candidates)
		{
			try
			{
				if (!File.Exists(candidate)) continue;
				DateTime writeUtc = File.GetLastWriteTimeUtc(candidate);
				if (nowUtc - writeUtc > TimeSpan.FromSeconds(25)) continue;
				if (writeUtc > newestWriteUtc) { newestWriteUtc = writeUtc; newestPath = candidate; }
			}
			catch { }
		}
		if (string.IsNullOrWhiteSpace(newestPath)) return false;

		string tail = ReadFileSliceShared(newestPath, fromEnd: true, maxBytes: 16384);
		if (string.IsNullOrWhiteSpace(tail)) return false;

		string[] lines = tail.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
		for (int i = lines.Length - 1; i >= Math.Max(0, lines.Length - 20); i--)
		{
			string line = lines[i].Trim();
			if (string.IsNullOrEmpty(line)) continue;
			if (i >= lines.Length - 2
				&& (line.IndexOf("launching game", StringComparison.OrdinalIgnoreCase) >= 0
					|| line.IndexOf("setup complete", StringComparison.OrdinalIgnoreCase) >= 0
					|| line.IndexOf("bake complete", StringComparison.OrdinalIgnoreCase) >= 0
					|| line.IndexOf("prewarm complete", StringComparison.OrdinalIgnoreCase) >= 0))
				return false;

			bool hasTexture = line.IndexOf("texture", StringComparison.OrdinalIgnoreCase) >= 0
				|| line.IndexOf("textura", StringComparison.OrdinalIgnoreCase) >= 0
				|| line.IndexOf("texpack", StringComparison.OrdinalIgnoreCase) >= 0
				|| line.IndexOf("larp-baker", StringComparison.OrdinalIgnoreCase) >= 0;
			bool hasShader = line.IndexOf("shader", StringComparison.OrdinalIgnoreCase) >= 0
				|| line.IndexOf("prewarm", StringComparison.OrdinalIgnoreCase) >= 0
				|| line.IndexOf("warming", StringComparison.OrdinalIgnoreCase) >= 0;
			bool hasPipeline = line.IndexOf("pipeline", StringComparison.OrdinalIgnoreCase) >= 0
				|| line.IndexOf("pso", StringComparison.OrdinalIgnoreCase) >= 0;
			bool hasBake = line.IndexOf("baking", StringComparison.OrdinalIgnoreCase) >= 0
				|| line.IndexOf("bake", StringComparison.OrdinalIgnoreCase) >= 0
				|| line.IndexOf("convert", StringComparison.OrdinalIgnoreCase) >= 0;
			if (!hasTexture && !hasShader && !hasPipeline && !hasBake) continue;

			Match ratio = GenericRatioProgressRegex.Match(line);
			if (ratio.Success
				&& TryParseFormattedUlong(ratio.Groups[1].Value, out ulong parsedDone)
				&& TryParseFormattedUlong(ratio.Groups[2].Value, out ulong parsedTotal)
				&& parsedTotal >= 2UL && parsedTotal <= 5_000_000UL && parsedDone < parsedTotal)
			{
				done = parsedDone; total = parsedTotal; remaining = parsedTotal - parsedDone;
			}
			else if (ratio.Success
				&& TryParseFormattedUlong(ratio.Groups[1].Value, out ulong eqDone)
				&& TryParseFormattedUlong(ratio.Groups[2].Value, out ulong eqTotal)
				&& eqTotal >= 2UL && eqDone >= eqTotal)
			{
				return false;
			}

			if (hasTexture && !hasShader && !hasPipeline) { kind = CompileKind.PreparingTextures; return true; }
			if (hasShader && !hasPipeline) { kind = CompileKind.CompilingShaders; return true; }
			bool isLoading = line.IndexOf("load", StringComparison.OrdinalIgnoreCase) >= 0
				|| line.IndexOf("carreg", StringComparison.OrdinalIgnoreCase) >= 0
				|| line.IndexOf("cache", StringComparison.OrdinalIgnoreCase) >= 0;
			kind = isLoading ? CompileKind.LoadingPipelines : CompileKind.CompilingPipelines;
			return true;
		}
		return false;
	}

	private static bool TryReadWindowTitleCompileProgress(Process proc, out ulong done, out ulong remaining, out ulong total, out CompileKind kind)
	{
		done = 0; remaining = 0; total = 0; kind = CompileKind.None;
		string title = TryGetMainWindowTitle(proc);
		if (string.IsNullOrWhiteSpace(title)) return false;

		bool hasShader = title.IndexOf("shader", StringComparison.OrdinalIgnoreCase) >= 0;
		bool hasPipeline = title.IndexOf("pipeline", StringComparison.OrdinalIgnoreCase) >= 0
			|| title.IndexOf("pso", StringComparison.OrdinalIgnoreCase) >= 0;
		bool hasTexture = title.IndexOf("texture", StringComparison.OrdinalIgnoreCase) >= 0
			|| title.IndexOf("textura", StringComparison.OrdinalIgnoreCase) >= 0;
		bool hasPrewarm = title.IndexOf("prewarm", StringComparison.OrdinalIgnoreCase) >= 0
			|| title.IndexOf("warming", StringComparison.OrdinalIgnoreCase) >= 0;
		bool hasBake = title.IndexOf("baking", StringComparison.OrdinalIgnoreCase) >= 0;
		if (!hasShader && !hasPipeline && !hasTexture && !hasPrewarm && !hasBake) return false;

		bool hasActionVerb = hasPrewarm || hasBake
			|| title.IndexOf("compil", StringComparison.OrdinalIgnoreCase) >= 0
			|| title.IndexOf("prepar", StringComparison.OrdinalIgnoreCase) >= 0
			|| title.IndexOf("build", StringComparison.OrdinalIgnoreCase) >= 0
			|| title.IndexOf("load", StringComparison.OrdinalIgnoreCase) >= 0
			|| title.IndexOf("carreg", StringComparison.OrdinalIgnoreCase) >= 0
			|| title.IndexOf("translat", StringComparison.OrdinalIgnoreCase) >= 0
			|| title.IndexOf("traduz", StringComparison.OrdinalIgnoreCase) >= 0
			|| title.IndexOf("warm", StringComparison.OrdinalIgnoreCase) >= 0
			|| title.IndexOf("bake", StringComparison.OrdinalIgnoreCase) >= 0
			|| title.IndexOf("cria", StringComparison.OrdinalIgnoreCase) >= 0
			|| title.IndexOf("gera", StringComparison.OrdinalIgnoreCase) >= 0;
		if (!hasActionVerb) return false;

		ulong minTotal = (hasTexture || hasBake) ? 2UL : 10UL;
		Match ratio = GenericRatioProgressRegex.Match(title);
		if (ratio.Success
			&& TryParseFormattedUlong(ratio.Groups[1].Value, out ulong parsedDone)
			&& TryParseFormattedUlong(ratio.Groups[2].Value, out ulong parsedTotal)
			&& parsedTotal >= minTotal && parsedTotal <= 5_000_000UL && parsedDone <= parsedTotal)
		{
			done = parsedDone; total = parsedTotal; remaining = parsedTotal - parsedDone;
		}

		if (hasTexture && !hasShader && !hasPipeline) { kind = CompileKind.PreparingTextures; return true; }
		if ((hasShader || hasPrewarm || hasBake) && !hasPipeline) { kind = CompileKind.CompilingShaders; return true; }

		bool isLoading = title.IndexOf("load", StringComparison.OrdinalIgnoreCase) >= 0
			|| title.IndexOf("carreg", StringComparison.OrdinalIgnoreCase) >= 0;
		kind = isLoading ? CompileKind.LoadingPipelines : CompileKind.CompilingPipelines;
		return true;
	}

	private static string TryGetMainWindowTitle(Process proc)
	{
		if (proc == null)
		{
			return null;
		}

		try
		{
			proc.Refresh();
			return proc.MainWindowTitle;
		}
		catch
		{
			return null;
		}
	}
	private static RadioPlaybackInfo ReadCurrentRadioInfo(IMemoryAccessor mem, Process proc, out uint stationHash)
	{
		stationHash = 0;
		if (cachedRadioMgrPtrAddr == 0)
		{
			return null;
		}

		if (!TryReadValue(mem, cachedRadioMgrPtrAddr, out ulong mgrPtr) || mgrPtr < 0x10000)
		{
			return null;
		}

		ulong stationPtr = 0;
		bool vehicleRadioActive =
			(TryReadValue(mem, mgrPtr + OffRadioVehiclePlayingFlag, out uint vehiclePlayingFlag) && vehiclePlayingFlag != 0u)
			|| (TryReadValue(mem, mgrPtr + OffRadioActiveVehiclePlayer, out ulong vehiclePlayerPtr) && vehiclePlayerPtr >= 0x10000)
			|| (TryReadValue(mem, mgrPtr + OffRadioVehicleStateId, out uint vehicleStateId) && vehicleStateId != 0xFFFFFFFFu && vehicleStateId != 0u);

		if (vehicleRadioActive)
		{
			TryReadValue(mem, mgrPtr + OffRadioActiveVehicleStation, out stationPtr);
		}

		if (stationPtr < 0x10000
			&& TryReadEmitterState(mem, mgrPtr, out bool isEmitterPlaying, out ulong emitterStation)
			&& isEmitterPlaying)
		{
			stationPtr = emitterStation;
		}

		if (stationPtr < 0x10000)
		{
			return null;
		}

		if (!TryReadValue(mem, stationPtr + OffStationMetadataPtr, out ulong metaPtr) || metaPtr < 0x10000)
		{
			return null;
		}

		if (!TryReadValue(mem, metaPtr + OffStationMetadataHash, out stationHash) || stationHash == 0)
		{
			return null;
		}

		if (stationHash >= CustomRadioHashMin && stationHash <= CustomRadioHashMax)
		{
			if (TryReadCustomRadioLog(proc, out string customStation, out string customTrack))
			{
				SplitArtistAndSong(customTrack, out string customArtist, out string customSong);
				return new RadioPlaybackInfo
				{
					StationName = string.IsNullOrWhiteSpace(customStation) ? "Custom Radio" : customStation,
					FormattedTrack = customSong,
					SongTitle = customSong,
					ArtistName = customArtist,
					IsCustomRadio = true
				};
			}

			return new RadioPlaybackInfo
			{
				StationName = "Spotify",
				IsCustomRadio = true
			};
		}

		string stationName = LookupCText(mem, stationHash, forceRefreshOnMiss: true);
		if (string.IsNullOrWhiteSpace(stationName) && !RadioStationCatalog.TryGetValue(stationHash, out stationName))
		{
			return null;
		}

		var info = new RadioPlaybackInfo
		{
			StationName = stationName,
			IsCustomRadio = false
		};

		if (TryReadNativeTrack(mem, stationPtr, out string song, out string artist))
		{
			info.SongTitle = song;
			info.ArtistName = artist;
			info.FormattedTrack = !string.IsNullOrWhiteSpace(song) ? song : artist;
		}

		return info;
	}

	private static bool TryReadEmitterState(IMemoryAccessor mem, ulong mgrPtr, out bool isPlaying, out ulong stationPtr)
	{
		isPlaying = false;
		stationPtr = 0;

		if (cachedEntityMgrPtrAddr == 0)
		{
			return false;
		}

		if (!TryReadValue(mem, cachedEntityMgrPtrAddr, out ulong entMgrPtr) || entMgrPtr < 0x10000)
		{
			return false;
		}

		if (!TryReadValue(mem, entMgrPtr + OffEntityMgrLocalSlot, out ulong localSlotPtr) || localSlotPtr < 0x10000)
		{
			return false;
		}

		if (!TryReadValue(mem, localSlotPtr + OffLocalSlotKey, out ulong playerKey) || playerKey == 0)
		{
			return false;
		}

		if (!TryReadValue(mem, mgrPtr + OffRadioBucketsCount, out uint bucketCount)
			|| bucketCount == 0
			|| bucketCount > 1024
			|| (bucketCount & (bucketCount - 1)) != 0)
		{
			return false;
		}

		if (!TryReadValue(mem, mgrPtr + OffRadioBucketsPtr, out ulong bucketsPtr) || bucketsPtr < 0x10000)
		{
			return false;
		}

		ulong emitterPtr = LookupSwissTable(mem, bucketsPtr, bucketCount, playerKey);
		if (emitterPtr < 0x10000)
		{
			return false;
		}

		if (!TryReadValue(mem, emitterPtr + OffEmitterIsPlaying, out byte playingFlag))
		{
			return false;
		}

		isPlaying = playingFlag != 0;
		if (isPlaying)
		{
			TryReadValue(mem, emitterPtr + OffEmitterActiveStation, out stationPtr);
		}

		return true;
	}

	private static bool TryReadNativeTrack(IMemoryAccessor mem, ulong stationPtr, out string song, out string artist)
	{
		song = null;
		artist = null;

		if (!TryReadValue(mem, stationPtr + OffStationTrackListCount, out uint tlCount)
			|| tlCount == 0
			|| tlCount > 32)
		{
			return false;
		}

		if (!TryReadValue(mem, stationPtr + OffStationTrackListsPtr, out ulong tlArrPtr) || tlArrPtr < 0x10000)
		{
			return false;
		}

		for (uint i = 0; i < tlCount; i++)
		{
			if (!TryReadValue(mem, tlArrPtr + i * 8UL, out ulong tlPtr) || tlPtr < 0x10000)
			{
				continue;
			}

			if (!TryReadValue(mem, tlPtr + OffTrackListType, out uint tlType) || tlType != 1u)
			{
				continue;
			}

			if (!TryReadValue(mem, tlPtr + OffTrackListState, out uint tlState) || (tlState != 4u && tlState != 5u))
			{
				continue;
			}

			if (!TryReadValue(mem, tlPtr + OffTrackListInfoPtr, out ulong infoPtr) || infoPtr < 0x10000)
			{
				continue;
			}

			if (!TryReadValue(mem, infoPtr + OffTrackInfoId, out uint trackId) || trackId < 100u || trackId > 999999u)
			{
				continue;
			}

			string rawSong = LookupCText(mem, Joaat32(trackId.ToString(CultureInfo.InvariantCulture) + "S"));
			string rawArtist = LookupCText(mem, Joaat32(trackId.ToString(CultureInfo.InvariantCulture) + "A"));
			if (!string.IsNullOrWhiteSpace(rawSong) || !string.IsNullOrWhiteSpace(rawArtist))
			{
				song = FormatDisplayName(rawSong);
				artist = FormatDisplayName(rawArtist);
				return true;
			}
		}

		return false;
	}

	private static bool TryReadCustomRadioLog(Process proc, out string station, out string track)
	{
		station = cachedCustomRadioStation;
		track = cachedCustomRadioPlaying ? cachedCustomRadioTrack : null;

		if (DateTime.UtcNow < nextCustomRadioLogPollUtc)
		{
			return !string.IsNullOrWhiteSpace(station) || !string.IsNullOrWhiteSpace(track);
		}

		nextCustomRadioLogPollUtc = DateTime.UtcNow.AddMilliseconds(1500);

		string logsDir = GetRunnerLogsDirectory(proc, IntPtr.Zero);
		if (string.IsNullOrWhiteSpace(logsDir))
		{
			return false;
		}

		string logPath = Path.Combine(logsDir, "custom-radio.log");
		if (!File.Exists(logPath))
		{
			return false;
		}

		string tail = ReadFileSliceShared(logPath, fromEnd: true, maxBytes: 16384);
		if (string.IsNullOrEmpty(tail))
		{
			return false;
		}

		string[] lines = tail.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
		string latestStation = cachedCustomRadioStation;
		string latestTrack = cachedCustomRadioTrack;
		bool playing = cachedCustomRadioPlaying;

		foreach (string line in lines)
		{
			Match tuned = CustomRadioTunedRegex.Match(line);
			if (tuned.Success)
			{
				latestStation = tuned.Groups[1].Value.Trim();
				continue;
			}

			Match nowPlaying = CustomRadioNowPlayingRegex.Match(line);
			if (nowPlaying.Success)
			{
				string candidate = nowPlaying.Groups[1].Value.Trim();
				if (!IsSpotifyPlaceholder(candidate))
				{
					latestTrack = candidate;
					playing = true;
				}
				continue;
			}

			if (line.IndexOf("must be paused", StringComparison.OrdinalIgnoreCase) >= 0
				|| line.IndexOf("switched to Stock Radio", StringComparison.OrdinalIgnoreCase) >= 0)
			{
				playing = false;
			}
		}

		cachedCustomRadioStation = latestStation;
		cachedCustomRadioTrack = latestTrack;
		cachedCustomRadioPlaying = playing;

		station = cachedCustomRadioStation;
		track = cachedCustomRadioPlaying ? cachedCustomRadioTrack : null;
		return !string.IsNullOrWhiteSpace(station) || !string.IsNullOrWhiteSpace(track);
	}

	private static bool IsSpotifyPlaceholder(string value)
	{
		if (string.IsNullOrWhiteSpace(value))
		{
			return true;
		}

		return value.StartsWith("Connecting", StringComparison.OrdinalIgnoreCase)
			|| value.StartsWith("Paused", StringComparison.OrdinalIgnoreCase)
			|| value.StartsWith("Spotify Desktop", StringComparison.OrdinalIgnoreCase)
			|| value.StartsWith("Spotify Web Player", StringComparison.OrdinalIgnoreCase);
	}

	private static void SplitArtistAndSong(string rawTrack, out string artist, out string song)
	{
		artist = null;
		song = null;

		if (string.IsNullOrWhiteSpace(rawTrack))
		{
			return;
		}

		string trimmed = rawTrack.Trim();
		int sep = trimmed.IndexOf(" - ", StringComparison.Ordinal);
		if (sep > 0 && sep + 3 < trimmed.Length)
		{
			artist = trimmed.Substring(0, sep).Trim();
			song = trimmed.Substring(sep + 3).Trim();
			return;
		}

		song = trimmed;
	}

	private static string BuildRadioLine(RadioPlaybackInfo info)
	{
		if (info == null || string.IsNullOrWhiteSpace(info.StationName))
		{
			return null;
		}

		// 17s cycle: 0-11s song (12s) | 12-16s artist (5s)
		int sec = (int)(((uint)Environment.TickCount / 1000u) % 17u);

		string song = !string.IsNullOrWhiteSpace(info.SongTitle) ? info.SongTitle : info.FormattedTrack;
		string artist = info.ArtistName;

		if (!string.IsNullOrWhiteSpace(song) && !string.IsNullOrWhiteSpace(artist))
		{
			bool showArtist = sec >= 12;
			string focus = showArtist ? artist : song;
			return $"\u266A {focus} / {info.StationName}";
		}

		if (!string.IsNullOrWhiteSpace(song))
		{
			return $"\u266A {song} / {info.StationName}";
		}

		return $"\u266A {info.StationName}";
	}

	private static string FormatDisplayName(string text)
	{
		if (string.IsNullOrWhiteSpace(text))
		{
			return null;
		}

		string trimmed = text.Trim();
		bool hasLower = false;
		bool hasUpper = false;
		foreach (char ch in trimmed)
		{
			if (char.IsLower(ch)) hasLower = true;
			else if (char.IsUpper(ch)) hasUpper = true;
		}

		if (hasUpper && !hasLower && trimmed.Length > 4)
		{
			return CultureInfo.InvariantCulture.TextInfo.ToTitleCase(trimmed.ToLowerInvariant());
		}

		return trimmed;
	}

	private static string TrimDiscordLine(string text)
	{
		if (string.IsNullOrWhiteSpace(text))
		{
			return null;
		}

		return text.Length <= 125 ? text : text.Substring(0, 122).TrimEnd() + "...";
	}
	private static ulong LookupSwissTable(IMemoryAccessor mem, ulong bucketsPtr, uint bucketCount, ulong key)
	{
		byte tag = (byte)(key & 0x7Fu);
		uint mask = bucketCount - 1u;
		uint groupIdx = ((uint)(key >> 7)) & mask;

		for (uint step = 0; step < bucketCount; step++)
		{
			if (!mem.TryReadBytes(bucketsPtr + (ulong)groupIdx * 0x110UL, 0x110, out byte[] group) || group == null || group.Length < 0x110)
			{
				return 0;
			}

			bool hasEmpty = false;
			for (int slot = 0; slot < 16; slot++)
			{
				byte ctrl = group[slot];
				if (ctrl == tag)
				{
					ulong slotKey = BitConverter.ToUInt64(group, 0x10 + slot * 16);
					if (slotKey == key)
					{
						return BitConverter.ToUInt64(group, 0x18 + slot * 16);
					}
				}
				else if (ctrl == 0x80)
				{
					hasEmpty = true;
				}
			}

			if (hasEmpty)
			{
				return 0;
			}

			groupIdx = (groupIdx + 1u) & mask;
		}

		return 0;
	}

	private static string LookupCText(IMemoryAccessor mem, uint hash, bool forceRefreshOnMiss = false)
	{
		if (hash == 0 || cachedCTextPoolAddr == 0)
		{
			return null;
		}

		if (CTextCache.TryGetValue(hash, out string cached))
		{
			return cached;
		}

		if (CTextTables.Count == 0 || DateTime.UtcNow >= nextCTextPoolRefreshUtc)
		{
			RefreshCTextTables(mem);
		}

		string resolved = LookupCTextInLoadedTables(mem, hash);
		if (resolved == null && forceRefreshOnMiss)
		{
			RefreshCTextTables(mem);
			resolved = LookupCTextInLoadedTables(mem, hash);
		}

		if (!string.IsNullOrEmpty(resolved))
		{
			CTextCache[hash] = resolved;
			return resolved;
		}

		return null;
	}

	private static string LookupCTextInLoadedTables(IMemoryAccessor mem, uint hash)
	{
		byte h2 = (byte)(hash & 0x7Fu);
		for (int t = 0; t < CTextTables.Count; t++)
		{
			var tbl = CTextTables[t];
			if (tbl.BucketCount == 0 || tbl.BucketsPtr < 0x10000)
			{
				continue;
			}

			uint mask = tbl.BucketCount - 1u;
			uint bucketIdx = (hash >> 7) & mask;

			for (uint step = 0; step < tbl.BucketCount; step++)
			{
				if (!mem.TryReadBytes(tbl.BucketsPtr + (ulong)bucketIdx * 0x110UL, 0x110, out byte[] bucket) || bucket == null || bucket.Length < 0x110)
				{
					break;
				}

				bool hasEmpty = false;
				for (int s = 0; s < 16; s++)
				{
					byte ctrl = bucket[s];
					if (ctrl == h2)
					{
						uint entryHash = BitConverter.ToUInt32(bucket, 0x10 + s * 16);
						if (entryHash == hash)
						{
							ulong objPtr = BitConverter.ToUInt64(bucket, 0x18 + s * 16);
							if (objPtr > 0x10000 && TryReadValue(mem, objPtr + 8UL, out ulong strPtr) && strPtr > 0x10000)
							{
								if (mem.TryReadBytes(strPtr, 128, out byte[] raw) && raw != null && raw.Length > 0)
								{
									int len = Array.IndexOf(raw, (byte)0);
									if (len < 0) len = raw.Length;
									string resolved = Encoding.UTF8.GetString(raw, 0, len).Trim();
									if (!string.IsNullOrEmpty(resolved))
									{
										return resolved;
									}
								}
							}
						}
					}
					else if ((ctrl & 0x80) != 0)
					{
						hasEmpty = true;
					}
				}

				if (hasEmpty)
				{
					break;
				}

				bucketIdx = (bucketIdx + 1u) & mask;
			}
		}

		return null;
	}

	private static void RefreshCTextTables(IMemoryAccessor mem)
	{
		nextCTextPoolRefreshUtc = DateTime.UtcNow.AddSeconds(30);
		CTextTables.Clear();

		if (!mem.TryReadBytes(cachedCTextPoolAddr, 0x70, out byte[] pool) || pool == null || pool.Length < 0x68)
		{
			return;
		}

		ulong arrBase = BitConverter.ToUInt64(pool, 0x38);
		uint stride = BitConverter.ToUInt32(pool, 0x40);
		uint cap = BitConverter.ToUInt32(pool, 0x44);
		ulong bitmapPtr = BitConverter.ToUInt64(pool, 0x60);

		if (arrBase < 0x10000 || bitmapPtr < 0x10000 || stride == 0 || stride > 64 || cap == 0 || cap > 20000)
		{
			return;
		}

		int neededBytes = (int)((cap + 7u) / 8u);
		if (!mem.TryReadBytes(bitmapPtr, neededBytes, out byte[] bitmap) || bitmap == null || bitmap.Length < neededBytes)
		{
			return;
		}

		for (uint i = 0; i < cap; i++)
		{
			if (((bitmap[i >> 3] >> (int)(i & 7u)) & 1) == 0)
			{
				continue;
			}

			if (!TryReadValue(mem, arrBase + (ulong)i * stride, out ulong p1) || p1 < 0x10000)
			{
				continue;
			}

			if (!TryReadValue(mem, p1, out ulong p2) || p2 < 0x10000)
			{
				continue;
			}

			if (!mem.TryReadBytes(p2, 16, out byte[] hdr) || hdr == null || hdr.Length < 16)
			{
				continue;
			}

			uint nb = BitConverter.ToUInt32(hdr, 0);
			ulong bptr = BitConverter.ToUInt64(hdr, 8);
			if (nb > 0 && nb <= 65536 && (nb & (nb - 1u)) == 0 && bptr > 0x10000)
			{
				CTextTables.Add(new CTextTableEntry { BucketCount = nb, BucketsPtr = bptr });
			}
		}
	}

	private static uint Joaat32(string text)
	{
		uint hash = 0;
		for (int i = 0; i < text.Length; i++)
		{
			char ch = text[i];
			if (ch >= 'A' && ch <= 'Z')
			{
				ch = (char)(ch + 32);
			}
			hash += (byte)ch;
			hash += hash << 10;
			hash ^= hash >> 6;
		}
		hash += hash << 3;
		hash ^= hash >> 11;
		hash += hash << 15;
		return hash;
	}
	private static bool TryReadActiveMission(IMemoryAccessor mem, out uint missionHash, out string missionName, out bool isRandomEvent, bool isPt, bool isStoryTemplate)
	{
		missionHash = 0;
		missionName = null;
		isRandomEvent = false;

		if (cachedActiveMissionBaseAddr != 0)
		{
			const int maxSlots = 16;
			const int slotSize = 0x20;
			if (mem.TryReadBytes(cachedActiveMissionBaseAddr, maxSlots * slotSize, out byte[] block) && block != null && block.Length >= slotSize)
			{
				uint fallbackHash = 0;
				int slotCount = block.Length / slotSize;
				for (int slot = 0; slot < slotCount; slot++)
				{
					int off = slot * slotSize;
					ulong guidLo = BitConverter.ToUInt64(block, off + 0x00);
					ulong guidHi = BitConverter.ToUInt64(block, off + 0x08);
					uint labelHash = BitConverter.ToUInt32(block, off + 0x10);
					bool hasActiveGuid = guidLo != 0UL || guidHi != 0UL;
					if (labelHash == 0 || !hasActiveGuid)
					{
						continue;
					}

					string resolved = FormatDisplayName(LookupCText(mem, labelHash, forceRefreshOnMiss: true));
					if (string.IsNullOrWhiteSpace(resolved) && MissionCatalog.TryGetValue(labelHash, out LocalizedLabel entry))
					{
						resolved = entry.Get(isPt);
					}

					if (!string.IsNullOrWhiteSpace(resolved))
					{
						missionHash = labelHash;
						missionName = resolved;
						return true;
					}

					if (fallbackHash == 0)
					{
						fallbackHash = labelHash;
					}
				}

				if (fallbackHash != 0)
				{
					missionHash = fallbackHash;
					if (isStoryTemplate)
					{
						return true;
					}
					isRandomEvent = true;
					return false;
				}
			}
		}

		if (cachedMissionPlaythroughAddr == 0 || cachedMissionContentIdAddr == 0)
		{
			return false;
		}

		if (TryReadMissionSlot(mem, cachedMissionPlaythroughAddr, cachedMissionContentIdAddr, out missionHash, out missionName, isPt, isStoryTemplate))
		{
			return true;
		}

		return TryReadMissionSlot(
			mem,
			cachedMissionPlaythroughAddr + SecondaryMissionSlotDelta,
			cachedMissionContentIdAddr + SecondaryMissionSlotDelta,
			out missionHash,
			out missionName,
			isPt,
			isStoryTemplate);
	}

	private static bool TryReadMissionSlot(IMemoryAccessor mem, ulong playthroughAddr, ulong contentIdAddr, out uint missionHash, out string missionName, bool isPt, bool isStoryTemplate)
	{
		missionHash = 0;
		missionName = null;

		if (!TryReadValue(mem, playthroughAddr, out ulong playthroughId) || playthroughId == 0)
		{
			return false;
		}

		if (!TryReadValue(mem, contentIdAddr, out uint contentHash) || contentHash == 0)
		{
			return false;
		}

		missionHash = contentHash;
		missionName = FormatDisplayName(LookupCText(mem, contentHash, forceRefreshOnMiss: true));
		if (string.IsNullOrWhiteSpace(missionName) && MissionCatalog.TryGetValue(contentHash, out LocalizedLabel entry))
		{
			missionName = entry.Get(isPt);
		}

		return !string.IsNullOrWhiteSpace(missionName) || isStoryTemplate;
	}

	private static int ResolveChapterNumber(uint chapterHash)
	{
		switch (chapterHash)
		{
			case Chapter1: return 1;
			case Chapter2: return 2;
			case Chapter3: return 3;
			case Chapter4: return 4;
			case Chapter5: return 5;
			default: return 0;
		}
	}

	private static string ResolveMode(uint modeHash, bool isPt)
	{
		switch (modeHash)
		{
			case ModeFreeRoam: return isPt ? "Modo Livre" : "Free Roam";
			case ModeStory: return isPt ? "História" : "Story";
			default: return null;
		}
	}

	private static string ResolveActivity(IMemoryAccessor mem, uint activityHash, bool isPt)
	{
		switch (activityHash)
		{
			case ActivityRacing: return isPt ? "Corrida" : "Racing";
			case ActivityShopping: return isPt ? "Compras" : "Shopping";
			case 0: return null;
			default:
				string fromText = FormatDisplayName(LookupCText(mem, activityHash));
				if (!string.IsNullOrWhiteSpace(fromText))
				{
					return fromText;
				}
				return isPt ? "Em Atividade" : "In Activity";
		}
	}
	private static string ResolveCharacter(uint pedHash)
	{
		switch (pedHash)
		{
			case PedJason:
				return "Jason";
			case PedLucia:
				return "Lucia";
			case PedJasonAndLucia:
				return "Jason & Lucia";
			default:
				return null;
		}
	}

	private static string ResolveRegion(IMemoryAccessor mem, uint regionHash)
	{
		if (regionHash == 0)
		{
			return null;
		}

		if (RegionCatalog.TryGetValue(regionHash, out string name))
		{
			return name;
		}

		string fromText = FormatDisplayName(LookupCText(mem, regionHash));
		if (!string.IsNullOrWhiteSpace(fromText))
		{
			RegionCatalog[regionHash] = fromText;
			return fromText;
		}

		return null;
	}

	private static void TryReadDynamicLocation(
		IMemoryAccessor mem,
		string regionName,
		out string interiorName,
		out string hudAreaName,
		out string shortLocation,
		out string formattedLocation,
		bool isPt)
	{
		interiorName = null;
		hudAreaName = null;
		shortLocation = null;
		formattedLocation = null;

		uint interiorHash = 0;
		if (cachedInteriorPlaceHashAddr != 0
			&& TryReadValue(mem, cachedInteriorPlaceHashAddr, out uint rawIntHash)
			&& rawIntHash != 0)
		{
			interiorHash = rawIntHash;
			interiorName = FormatDisplayName(LookupCText(mem, interiorHash, forceRefreshOnMiss: true));
		}

		if (cachedHudAreaHashAddr != 0
			&& TryReadValue(mem, cachedHudAreaHashAddr, out uint rawHudHash)
			&& rawHudHash != 0)
		{
			hudAreaName = FormatDisplayName(LookupCText(mem, rawHudHash, forceRefreshOnMiss: true));
		}

		if (interiorHash == 0 && !string.IsNullOrWhiteSpace(hudAreaName))
		{
			lastKnownOutsideArea = hudAreaName;
			lastKnownOutsideRegion = regionName;
		}

		string inCap = isPt ? "Em" : "In";
		string inLower = inCap.ToLowerInvariant();

		if (!string.IsNullOrWhiteSpace(interiorName))
		{
			shortLocation = interiorName;

			string district = (!string.IsNullOrWhiteSpace(lastKnownOutsideArea)
				&& !string.Equals(lastKnownOutsideArea, interiorName, StringComparison.OrdinalIgnoreCase)
				&& (string.IsNullOrWhiteSpace(regionName) || string.IsNullOrWhiteSpace(lastKnownOutsideRegion)
					|| string.Equals(lastKnownOutsideRegion, regionName, StringComparison.OrdinalIgnoreCase)))
				? lastKnownOutsideArea
				: null;

			bool hasRegion = !string.IsNullOrWhiteSpace(regionName)
				&& !string.Equals(regionName, interiorName, StringComparison.OrdinalIgnoreCase);
			bool hasDistinctDistrict = !string.IsNullOrWhiteSpace(district)
				&& (!hasRegion || !string.Equals(district, regionName, StringComparison.OrdinalIgnoreCase));

			if (hasDistinctDistrict && hasRegion)
			{
				formattedLocation = $"{inCap} {interiorName}, {district}, {inLower} {regionName}";
			}
			else if (hasRegion)
			{
				formattedLocation = $"{inCap} {interiorName}, {inLower} {regionName}";
			}
			else if (hasDistinctDistrict)
			{
				formattedLocation = $"{inCap} {interiorName}, {inLower} {district}";
			}
			else
			{
				formattedLocation = $"{inCap} {interiorName}";
			}

			return;
		}

		if (!string.IsNullOrWhiteSpace(hudAreaName))
		{
			shortLocation = hudAreaName;

			if (!string.IsNullOrWhiteSpace(regionName)
				&& !string.Equals(hudAreaName, regionName, StringComparison.OrdinalIgnoreCase))
			{
				formattedLocation = $"{inCap} {hudAreaName} - {regionName}";
			}
			else
			{
				formattedLocation = $"{inCap} {hudAreaName}";
			}
		}
	}
	private static bool TryGetMainModuleBounds(Process proc, out ulong baseAddr, out int size)
	{
		baseAddr = 0;
		size = 0;
		IntPtr h = Wow64MemoryHelper.OpenProcess(0x0410, false, proc.Id);
		if (h != IntPtr.Zero && h != new IntPtr(-1))
		{
			try
			{
				if (Wow64MemoryHelper.IsProcess64Bit(h) && IntPtr.Size == 4)
				{
					return Wow64MemoryHelper.Get64BitModuleInfo(h, out baseAddr, out size, out _);
				}
			}
			finally
			{
				Wow64MemoryHelper.CloseHandle(h);
			}
		}

		try
		{
			ProcessModule main = proc.MainModule;
			if (main != null)
			{
				baseAddr = (ulong)main.BaseAddress.ToInt64();
				size = main.ModuleMemorySize;
				return baseAddr != 0 && size > 0;
			}
		}
		catch
		{
		}

		return false;
	}

	private static bool TryFindGuestImage(Process proc, out ulong modBase, out int modSize, out List<SectionInfo> sections)
	{
		modBase = 0;
		modSize = 0;
		sections = new List<SectionInfo>();

		IntPtr h = Wow64MemoryHelper.OpenProcess(0x0410, false, proc.Id);
		if (h != IntPtr.Zero && h != new IntPtr(-1))
		{
			try
			{
				bool is64 = Wow64MemoryHelper.IsProcess64Bit(h);
				if (is64 && IntPtr.Size == 4)
				{
					if (Wow64MemoryHelper.Get64BitLargestModule(h, MinGuestImageBytes, out modBase, out modSize, out _, out sections))
					{
						return true;
					}
				}
				else
				{
					try
					{
						ulong bestBase = 0;
						int bestSize = 0;
						foreach (ProcessModule mod in proc.Modules)
						{
							if (mod != null && mod.ModuleMemorySize >= MinGuestImageBytes && mod.ModuleMemorySize > bestSize)
							{
								bestBase = (ulong)mod.BaseAddress.ToInt64();
								bestSize = mod.ModuleMemorySize;
							}
						}

						if (bestBase != 0)
						{
							modBase = bestBase;
							modSize = bestSize;
							Wow64MemoryHelper.TryValidate64BitPeImage(h, is64, modBase, MinGuestImageBytes, out _, out sections);
							return true;
						}
					}
					catch
					{
					}
				}

				if (is64 && Wow64MemoryHelper.Find64BitMappedPeImage(h, true, MinGuestImageBytes, new[] { 0x140000000UL }, out modBase, out modSize, out sections))
				{
					return true;
				}

				if (is64 && TryResolveRelocatedGuestBaseFromLog(proc, h, out ulong relocBase)
					&& Wow64MemoryHelper.TryValidate64BitPeImage(h, true, relocBase, MinGuestImageBytes, out modSize, out sections))
				{
					modBase = relocBase;
					return true;
				}

				if (is64 && TryResolveLogMappedModule(proc, h, out ulong logBase, out int logSize, out List<SectionInfo> logSections))
				{
					modBase = logBase;
					modSize = logSize;
					sections = logSections;
					return true;
				}
			}
			finally
			{
				Wow64MemoryHelper.CloseHandle(h);
			}
		}

		return false;
	}

	private static string GetRunnerLogsDirectory(Process proc, IntPtr existingHandle)
	{
		if (!string.IsNullOrWhiteSpace(cachedRunnerLogsDir) && Directory.Exists(cachedRunnerLogsDir))
            return cachedRunnerLogsDir;

        if (proc == null || DateTime.UtcNow < nextRunnerLogsRetryUtc)
            return null;

        cachedRunnerLogsDir = null;
        nextRunnerLogsRetryUtc = DateTime.UtcNow.AddSeconds(5);

		string procPath = null;
		if (existingHandle != IntPtr.Zero)
		{
			procPath = Wow64MemoryHelper.GetProcessImagePath(existingHandle);
		}
		else
		{
			IntPtr h = Wow64MemoryHelper.OpenProcess(0x0410, false, proc.Id);
			if (h != IntPtr.Zero && h != new IntPtr(-1))
			{
				try
				{
					procPath = Wow64MemoryHelper.GetProcessImagePath(h);
				}
				finally
				{
					Wow64MemoryHelper.CloseHandle(h);
				}
			}
		}

		if (string.IsNullOrWhiteSpace(procPath))
		{
			return null;
		}

		try
		{
			string exeDir = Path.GetDirectoryName(procPath);
			if (string.IsNullOrWhiteSpace(exeDir))
			{
				return null;
			}

			string candidate = Path.Combine(exeDir, "logs");
			if (Directory.Exists(candidate))
			{
				cachedRunnerLogsDir = candidate;
				return cachedRunnerLogsDir;
			}

			DirectoryInfo parent = Directory.GetParent(exeDir);
			if (parent != null)
			{
				candidate = Path.Combine(parent.FullName, "logs");
				if (Directory.Exists(candidate))
				{
					cachedRunnerLogsDir = candidate;
					return cachedRunnerLogsDir;
				}

				DirectoryInfo grandParent = parent.Parent;
				if (grandParent != null)
				{
					candidate = Path.Combine(grandParent.FullName, "logs");
					if (Directory.Exists(candidate))
					{
						cachedRunnerLogsDir = candidate;
						return cachedRunnerLogsDir;
					}
				}
			}
		}
		catch
		{
		}

		return null;
	}

	private static bool TryGetLatestRunnerLog(Process proc, IntPtr existingHandle, out string runDirName, out string playLogPath)
	{
		runDirName = null;
		playLogPath = null;

		string logsDir = GetRunnerLogsDirectory(proc, existingHandle);
		if (string.IsNullOrWhiteSpace(logsDir))
		{
			return false;
		}

		DateTime minStartUtc = DateTime.UtcNow.AddHours(-12);
		try
		{
			minStartUtc = proc.StartTime.ToUniversalTime().AddSeconds(-30);
		}
		catch
		{
		}

		try
		{
			string bestDir = null;
			DateTime bestTime = DateTime.MinValue;
			foreach (string dir in Directory.GetDirectories(logsDir))
			{
				DateTime created = Directory.GetCreationTimeUtc(dir);
				DateTime modified = Directory.GetLastWriteTimeUtc(dir);
				DateTime ts = modified > created ? modified : created;
				string candidateLog = Path.Combine(dir, "play.log");
				if (File.Exists(candidateLog))
				{
					DateTime logMod = File.GetLastWriteTimeUtc(candidateLog);
					if (logMod > ts)
					{
						ts = logMod;
					}
				}
				if (ts >= minStartUtc && ts > bestTime)
				{
					bestTime = ts;
					bestDir = dir;
				}
			}

			if (string.IsNullOrWhiteSpace(bestDir))
			{
				return false;
			}

			runDirName = Path.GetFileName(bestDir);
			playLogPath = Path.Combine(bestDir, "play.log");
			return true;
		}
		catch
		{
			return false;
		}
	}

	private static bool TryResolveRelocatedGuestBaseFromLog(Process proc, IntPtr hProcess, out ulong candidateBase)
	{
		candidateBase = 0;

		if (!TryGetLatestRunnerLog(proc, hProcess, out string runDirName, out string playLogPath)
			|| string.IsNullOrWhiteSpace(playLogPath)
			|| (runDirName != null && runDirName.EndsWith("-compile", StringComparison.OrdinalIgnoreCase))
			|| !File.Exists(playLogPath))
		{
			return false;
		}

		string head = ReadFileSliceShared(playLogPath, fromEnd: false, maxBytes: 4096);
		if (string.IsNullOrEmpty(head))
		{
			return false;
		}

		Match m = LogMappedAtRegex.Match(head);
		return m.Success && ulong.TryParse(m.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out candidateBase);
	}

	private static bool TryResolveLogMappedModule(Process proc, IntPtr hProcess, out ulong modBase, out int modSize, out List<SectionInfo> sections)
	{
		modBase = 0;
		modSize = 0;
		sections = new List<SectionInfo>();

		string logsDir = GetRunnerLogsDirectory(proc, hProcess);
		if (string.IsNullOrWhiteSpace(logsDir))
		{
			return false;
		}

		string[] candidates =
		{
			Path.Combine(logsDir, "play-out.log"),
			Path.Combine(logsDir, "play.log"),
			Path.Combine(logsDir, "launcher.log")
		};

		foreach (string logPath in candidates)
		{
			if (!File.Exists(logPath))
			{
				continue;
			}

			string head = ReadFileSliceShared(logPath, fromEnd: false, maxBytes: 65536);
			Match match = LogMappedAtRegex.Match(head ?? string.Empty);
			if (match.Success
				&& ulong.TryParse(match.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ulong candidateBase)
				&& Wow64MemoryHelper.TryValidate64BitPeImage(hProcess, true, candidateBase, MinGuestImageBytes, out modSize, out sections))
			{
				modBase = candidateBase;
				return true;
			}
		}

		return false;
	}
	private static bool TryReadRunnerLogPipelineProgress(Process proc, out ulong done, out ulong remaining, out ulong total, out bool isLoadingCache)
	{
		done = 0;
		remaining = 0;
		total = 0;
		isLoadingCache = false;

		if (DateTime.UtcNow < nextRunnerLogPollUtc)
		{
			if (cachedLogCompiling)
			{
				done = cachedLogDone;
				remaining = cachedLogRemaining;
				total = cachedLogTotal;
				isLoadingCache = cachedLogLoadingCache;
				return true;
			}

			return false;
		}

		nextRunnerLogPollUtc = DateTime.UtcNow.AddSeconds(1);
		cachedLogCompiling = false;

		if (!TryGetLatestRunnerLog(proc, IntPtr.Zero, out string runDirName, out string playLogPath)
			|| string.IsNullOrWhiteSpace(runDirName)
			|| !runDirName.EndsWith("-compile", StringComparison.OrdinalIgnoreCase))
		{
			return false;
		}

		if (!File.Exists(playLogPath))
		{
			cachedLogCompiling = true;
			cachedLogDone = 0;
			cachedLogRemaining = 0;
			cachedLogTotal = 0;
			cachedLogLoadingCache = false;
			return true;
		}

		string tail = ReadFileSliceShared(playLogPath, fromEnd: true, maxBytes: 8192);
		if (!string.IsNullOrEmpty(tail))
		{
			MatchCollection matches = LogCompiledRegex.Matches(tail);
			if (matches.Count > 0)
			{
				Match last = matches[matches.Count - 1];
				if (ulong.TryParse(last.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong parsedDone)
					&& ulong.TryParse(last.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong parsedTotal)
					&& ulong.TryParse(last.Groups[3].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong parsedMade)
					&& ulong.TryParse(last.Groups[4].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out ulong parsedLoaded)
					&& parsedTotal >= 10UL)
				{
					ulong parsedRemaining = parsedTotal > parsedDone ? parsedTotal - parsedDone : 0UL;
					if (parsedRemaining == 0UL)
					{
						return false;
					}

					bool loadingCache;
					if (hasPrevLogCounts)
					{
						ulong deltaMade = parsedMade >= prevLogMade ? parsedMade - prevLogMade : parsedMade;
						ulong deltaLoaded = parsedLoaded >= prevLogLoaded ? parsedLoaded - prevLogLoaded : parsedLoaded;
						if (deltaMade > 0)
						{
							loadingCache = false;
						}
						else if (deltaLoaded > 0)
						{
							loadingCache = true;
						}
						else
						{
							loadingCache = parsedMade == 0 && parsedLoaded > 0;
						}
					}
					else
					{
						loadingCache = parsedMade == 0 && parsedLoaded > 0;
					}

					prevLogMade = parsedMade;
					prevLogLoaded = parsedLoaded;
					hasPrevLogCounts = true;

					cachedLogCompiling = true;
					cachedLogDone = parsedDone;
					cachedLogRemaining = parsedRemaining;
					cachedLogTotal = parsedTotal;
					cachedLogLoadingCache = loadingCache;

					done = cachedLogDone;
					remaining = cachedLogRemaining;
					total = cachedLogTotal;
					isLoadingCache = cachedLogLoadingCache;
					return true;
				}
			}
		}

		cachedLogCompiling = true;
		cachedLogDone = 0;
		cachedLogRemaining = 0;
		cachedLogTotal = 0;
		cachedLogLoadingCache = false;
		return true;
	}

	private static string ReadFileSliceShared(string path, bool fromEnd, int maxBytes)
	{
		try
		{
			using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
			{
				long len = fs.Length;
				if (len <= 0)
				{
					return string.Empty;
				}

				int toRead = (int)Math.Min(len, maxBytes);
				if (fromEnd && len > toRead)
				{
					fs.Seek(-toRead, SeekOrigin.End);
				}

				byte[] buf = new byte[toRead];
				int offset = 0;
				while (offset < toRead)
				{
					int read = fs.Read(buf, offset, toRead - offset);
					if (read <= 0)
					{
						break;
					}
					offset += read;
				}

				return Encoding.UTF8.GetString(buf, 0, offset);
			}
		}
		catch
		{
			return null;
		}
	}

	private static bool TryReadValue<T>(IMemoryAccessor mem, ulong address, out T value) where T : unmanaged
	{
		try
		{
			value = mem.Read<T>(address, true);
			return true;
		}
		catch
		{
			value = default;
			return false;
		}
	}

	private static ulong FindSignatureInRange(IMemoryAccessor mem, ulong startAddress, ulong length, string signature)
	{
		byte?[] pattern = ParseSignature(signature);
		if (pattern.Length == 0 || startAddress == 0 || length == 0)
		{
			return 0;
		}

		const int ChunkSize = 262144;
		int overlap = pattern.Length - 1;
		byte[] buffer = new byte[ChunkSize + overlap];

		ulong offset = 0;
		int carried = 0;
		while (offset < length)
		{
			int requested = (int)Math.Min((ulong)ChunkSize, length - offset);
			if (mem.TryReadBytes(startAddress + offset, requested, out byte[] chunk) && chunk != null && chunk.Length > 0)
			{
				Buffer.BlockCopy(chunk, 0, buffer, carried, chunk.Length);
				int totalBytes = carried + chunk.Length;
				int matchIndex = IndexOfPattern(buffer, totalBytes, pattern);
				if (matchIndex >= 0)
				{
					return startAddress + offset - (ulong)carried + (ulong)matchIndex;
				}

				carried = Math.Min(overlap, totalBytes);
				if (carried > 0)
				{
					Buffer.BlockCopy(buffer, totalBytes - carried, buffer, 0, carried);
				}
			}
			else
			{
				carried = 0;
			}
			offset += (ulong)requested;
		}

		return 0;
	}

	private static byte?[] ParseSignature(string sig)
	{
		string[] tokens = sig.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
		byte?[] result = new byte?[tokens.Length];
		for (int i = 0; i < tokens.Length; i++)
		{
			string tok = tokens[i].Trim();
			result[i] = (tok == "?" || tok == "??")
				? (byte?)null
				: byte.Parse(tok, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
		}
		return result;
	}

	private static int IndexOfPattern(byte[] data, int dataLength, byte?[] pattern)
	{
		int pLen = pattern.Length;
		int max = dataLength - pLen;
		for (int i = 0; i <= max; i++)
		{
			bool found = true;
			for (int j = 0; j < pLen; j++)
			{
				if (pattern[j].HasValue && data[i + j] != pattern[j].Value)
				{
					found = false;
					break;
				}
			}
			if (found)
			{
				return i;
			}
		}
		return -1;
	}
}
