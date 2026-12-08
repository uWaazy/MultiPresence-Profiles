using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using MultiPresenceProfiles.Common;

namespace MultiPresenceProfiles.Games.Rage9RunnerTitle;

public static class Rage9RunnerProvider
{
	public const string ProfileVersion = "v2";

	public static readonly string[] KnownRunnerProcesses =
	{
		"doomsday",
		"larp",
		"larp-amd",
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
		"xwine1"
	};

	private const int MinGuestImageBytes = 100 * 1024 * 1024;
	private const ulong FallbackTextScanBytes = 104UL * 1024 * 1024;

	// RIP-relative AOB signatures inside the guest .text section
	private const string RpBlockPattern = "44 8B 76 10 4D 85 F6 74 2E 4D 89 F0 48 8D 56 14 49 C1 E0 03 44 39 35 ?? ?? ?? ?? 73 07 44 89 35 ?? ?? ?? ?? 48 8D 0D ?? ?? ?? ??";
	private const string RadioManagerPattern = "48 89 CF 48 8B 0D ?? ?? ?? ?? 48 89 D6 E8 ?? ?? ?? ?? 31 C9 48 39 F8 0F 95 C1 C5 FA 10 44 8E 08";
	private const string RadioEmitterPattern = "8B 89 A0 0F 00 00 48 8B 96 A8 0F 00 00 E8 36 00 00 00 48 85 C0 74 09 80 B8 D7 03 00 00 00";
	private const string MissionBlockPattern = "48 8D 05 ?? ?? ?? ?? 4C 8D 15 ?? ?? ?? ?? 44 89 4C 24 20 45 89 CC B9 B1 96 4D 1E";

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

	// Radio SwissTable & emitter offsets
	private const ulong OffRadioBucketsCount = 0xFA0;
	private const ulong OffRadioBucketsPtr = 0xFA8;
	private const ulong OffEmitterActiveStation = 0x1C0;
	private const ulong OffEmitterIsPlaying = 0x3D7;
	private const ulong OffStationMetadataPtr = 0x360;
	private const ulong OffStationMetadataHash = 0x08;
	private const ulong OffEntityMgrLocalSlot = 0x20;
	private const ulong OffLocalSlotKey = 0x60;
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

	// Host integrators can populate these hash catalogs at startup
	public static readonly Dictionary<uint, string> CharacterCatalog = new Dictionary<uint, string>();
	public static readonly Dictionary<uint, string> RegionCatalog = new Dictionary<uint, string>();
	public static readonly Dictionary<uint, string> RadioStationCatalog = new Dictionary<uint, string>();
	public static readonly Dictionary<uint, LocalizedLabel> MissionCatalog = new Dictionary<uint, LocalizedLabel>();

	private static int cachedProcessId;
	private static ulong cachedRpBlockAddr;
	private static ulong cachedRadioMgrPtrAddr;
	private static ulong cachedEntityMgrPtrAddr;
	private static ulong cachedMissionContentIdAddr;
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
	private static bool resolvedRunnerLogsDir;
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

	private static readonly Regex LogCompiledRegex = new Regex(
		@"pipelines\s+compiled\s+(\d+)\s+of\s+(\d+):.*?(\d+)\s+made,\s+(\d+)\s+loaded",
		RegexOptions.Compiled | RegexOptions.IgnoreCase);
	private static readonly Regex LogMappedAtRegex = new Regex(
		@"mapped\s+at\s+0x([0-9A-Fa-f]{8,16})",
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
			bool isCompilingPipelines = TryReadPipelineProgress(mem, proc, out ulong pipeDone, out ulong pipeRemaining, out ulong pipeTotal, out bool isLoadingCache);

			if (cachedRpBlockAddr == 0)
			{
				return isCompilingPipelines && SetCompilingPipelines(snap, pipeDone, pipeRemaining, pipeTotal, isLoadingCache, isPt);
			}

			if (!mem.TryReadBytes(cachedRpBlockAddr, 0x44, out byte[] rpBytes) || rpBytes == null || rpBytes.Length < 0x14)
			{
				return isCompilingPipelines && SetCompilingPipelines(snap, pipeDone, pipeRemaining, pipeTotal, isLoadingCache, isPt);
			}

			uint templateHash = BitConverter.ToUInt32(rpBytes, 0x00);
			uint modeHash = BitConverter.ToUInt32(rpBytes, 0x08);
			uint attrCount = BitConverter.ToUInt32(rpBytes, 0x10);

			if (isCompilingPipelines && (templateHash == 0 || templateHash == TplMenu || templateHash == TplIdle))
			{
				return SetCompilingPipelines(snap, pipeDone, pipeRemaining, pipeTotal, isLoadingCache, isPt);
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

			string character = characterHash != 0 && CharacterCatalog.TryGetValue(characterHash, out string chName) ? chName : null;
			string regionName = regionHash != 0 && RegionCatalog.TryGetValue(regionHash, out string regName) ? regName : null;
			int chapterNum = ResolveChapterNumber(chapterHash);
			string chapterLabel = chapterNum > 0
				? (isPt ? $"Capítulo {chapterNum}" : $"Chapter {chapterNum}")
				: (templateHash == TplStoryChapter ? (isPt ? "Prólogo" : "Prologue") : null);
			string modeLabel = ResolveMode(modeHash, isPt);
			string activityLabel = ResolveActivity(activityHash, isPt);
			string radioStation = ReadCurrentRadioStation(mem, out uint radioHash);
			bool hasActiveMission = TryReadActiveMission(mem, out uint missionHash, out string missionName, isPt);

			if (templateHash == TplMenu || templateHash == TplIdle)
			{
				return SetMenuState(snap, templateHash, isPt, chapterLabel);
			}

			bool isWanted = templateHash == TplWanted;
			bool isStory = templateHash == TplStory || templateHash == TplStoryChapter;

			string details;
			var stateParts = new List<string>(3);

			if (hasActiveMission || isStory)
			{
				if (!string.IsNullOrWhiteSpace(missionName))
				{
					details = isPt ? $"Missão: {missionName}" : $"Mission: {missionName}";
				}
				else if (!string.IsNullOrWhiteSpace(chapterLabel))
				{
					details = isPt ? $"{chapterLabel} · História" : $"{chapterLabel} · Story";
				}
				else
				{
					details = isPt ? "Missão da História" : "Story Mission";
				}

				if (isWanted)
				{
					details += isPt ? " · Procurado" : " · Wanted";
				}

				if (!string.IsNullOrWhiteSpace(character)) stateParts.Add(character);
				if (!string.IsNullOrWhiteSpace(regionName)) stateParts.Add(regionName);
				if (!string.IsNullOrWhiteSpace(radioStation)) stateParts.Add(isPt ? $"Rádio: {radioStation}" : $"Radio: {radioStation}");
				else if (stateParts.Count < 2 && !string.IsNullOrWhiteSpace(modeLabel)) stateParts.Add(modeLabel);
			}
			else if (isWanted)
			{
				string wantedText = isPt ? "Procurado pela Polícia" : "Wanted by Police";
				details = !string.IsNullOrWhiteSpace(regionName) ? $"{wantedText} · {regionName}" : wantedText;
				if (!string.IsNullOrWhiteSpace(character)) stateParts.Add(character);
				if (!string.IsNullOrWhiteSpace(radioStation)) stateParts.Add(isPt ? $"Rádio: {radioStation}" : $"Radio: {radioStation}");
				else if (!string.IsNullOrWhiteSpace(modeLabel)) stateParts.Add(modeLabel);
			}
			else if (templateHash == TplActivity && !string.IsNullOrWhiteSpace(activityLabel))
			{
				details = !string.IsNullOrWhiteSpace(regionName) ? $"{activityLabel} · {regionName}" : activityLabel;
				if (!string.IsNullOrWhiteSpace(character)) stateParts.Add(character);
				if (!string.IsNullOrWhiteSpace(radioStation)) stateParts.Add(isPt ? $"Rádio: {radioStation}" : $"Radio: {radioStation}");
				else if (!string.IsNullOrWhiteSpace(chapterLabel)) stateParts.Add(chapterLabel);
			}
			else
			{
				string exploring = isPt ? "Explorando" : "Exploring";
				details = !string.IsNullOrWhiteSpace(regionName) ? $"{exploring} {regionName}" : (isPt ? "Modo Livre" : "Free Roam");
				if (!string.IsNullOrWhiteSpace(character)) stateParts.Add(character);
				if (!string.IsNullOrWhiteSpace(radioStation)) stateParts.Add(isPt ? $"Rádio: {radioStation}" : $"Radio: {radioStation}");
				else if (!string.IsNullOrWhiteSpace(modeLabel)) stateParts.Add(modeLabel);
			}

			snap.Details = details;
			snap.State = stateParts.Count > 0 ? string.Join(" · ", stateParts) : null;

			snap.Set("character", character ?? "");
			snap.Set("chapter", chapterLabel ?? "");
			snap.Set("region", regionName ?? "");
			snap.Set("region_hash", regionHash != 0 ? $"0x{regionHash:X8}" : "");
			snap.Set("mode", modeLabel ?? "");
			snap.Set("radio", radioStation ?? "");
			snap.Set("radio_hash", radioHash != 0 ? $"0x{radioHash:X8}" : "");
			snap.Set("mission", missionName ?? "");
			snap.Set("mission_hash", missionHash != 0 ? $"0x{missionHash:X8}" : "");
			snap.Set("wanted", isWanted ? "1" : "0");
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
		resolvedRunnerLogsDir = false;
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
	}

	private static bool SetMenuState(PresenceSnapshot snap, uint templateHash, bool isPt, string chapterLabel = null)
	{
		snap.Details = templateHash == TplIdle
			? (isPt ? "Ocioso" : "Idle")
			: (isPt ? "No Menu" : "In Menu");
		snap.State = !string.IsNullOrWhiteSpace(chapterLabel) ? chapterLabel : null;
		return true;
	}

	private static bool SetCompilingPipelines(PresenceSnapshot snap, ulong done, ulong remaining, ulong total, bool isLoadingCache, bool isPt)
	{
		CultureInfo culture = isPt ? CultureInfo.GetCultureInfo("pt-BR") : CultureInfo.InvariantCulture;
		string doneStr = done.ToString("N0", culture);
		string totalStr = total.ToString("N0", culture);
		string remStr = remaining.ToString("N0", culture);
		int pct = total > 0 ? (int)Math.Min(100UL, (done * 100UL) / total) : 0;

		string label = isLoadingCache
			? (isPt ? "Carregando pipelines" : "Loading pipelines")
			: (isPt ? "Compilando pipelines" : "Compiling pipelines");

		snap.Details = total > 0 ? $"{label}: {doneStr} / {totalStr}" : $"{label}...";
		snap.State = total > 0 ? (isPt ? $"Faltam {remStr} ({pct}%)" : $"{remStr} remaining ({pct}%)") : null;
		snap.LargeImageText = !string.IsNullOrWhiteSpace(snap.State) ? $"{snap.Details} · {snap.State}" : snap.Details;
		snap.Set("pipelines_done", done);
		snap.Set("pipelines_remaining", remaining);
		snap.Set("pipelines_total", total);
		snap.Set("pipelines_pct", pct);
		snap.Set("pipelines_mode", isLoadingCache ? "cache" : "compile");
		return true;
	}

	private static void ScanRunnerPipelineSignatures(IMemoryAccessor mem, Process proc)
	{
		scannedRunnerPipelines = true;

		if (!TryGetMainModuleBounds(proc, out ulong mainBase, out int mainSize))
		{
			return;
		}

		ulong scanLen = (ulong)Math.Min(mainSize, 24 * 1024 * 1024);
		ulong match = FindSignatureInRange(mem, mainBase, scanLen, RunnerPipelinePattern);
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
		}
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
	}

	private static bool TryReadPipelineProgress(IMemoryAccessor mem, Process proc, out ulong done, out ulong remaining, out ulong total, out bool isLoadingCache)
	{
		done = 0;
		remaining = 0;
		total = 0;
		isLoadingCache = false;

		if (cachedPipelineRemainingAddr == 0 || cachedPipelineDoneAddr == 0)
		{
			return TryReadRunnerLogPipelineProgress(proc, out done, out remaining, out total, out isLoadingCache);
		}

		if (!TryReadValue(mem, cachedPipelineRemainingAddr, out ulong rawRemaining)
			|| !TryReadValue(mem, cachedPipelineDoneAddr, out ulong rawDone))
		{
			return false;
		}

		if (rawRemaining > 5_000_000UL || rawDone > 5_000_000UL)
		{
			return false;
		}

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
			return false;
		}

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
		isLoadingCache = deltaCached > 0 && deltaCached >= deltaCompiled;

		return total >= 10UL;
	}

	private static string ReadCurrentRadioStation(IMemoryAccessor mem, out uint stationHash)
	{
		stationHash = 0;
		if (cachedRadioMgrPtrAddr == 0 || cachedEntityMgrPtrAddr == 0)
		{
			return null;
		}

		if (!TryReadValue(mem, cachedRadioMgrPtrAddr, out ulong mgrPtr) || mgrPtr < 0x10000
			|| !TryReadValue(mem, cachedEntityMgrPtrAddr, out ulong entMgrPtr) || entMgrPtr < 0x10000
			|| !TryReadValue(mem, entMgrPtr + OffEntityMgrLocalSlot, out ulong localSlotPtr) || localSlotPtr < 0x10000
			|| !TryReadValue(mem, localSlotPtr + OffLocalSlotKey, out ulong playerKey) || playerKey == 0)
		{
			return null;
		}

		if (!TryReadValue(mem, mgrPtr + OffRadioBucketsCount, out uint bucketCount)
			|| bucketCount == 0
			|| bucketCount > 1024
			|| (bucketCount & (bucketCount - 1)) != 0
			|| !TryReadValue(mem, mgrPtr + OffRadioBucketsPtr, out ulong bucketsPtr) || bucketsPtr < 0x10000)
		{
			return null;
		}

		ulong emitterPtr = LookupSwissTable(mem, bucketsPtr, bucketCount, playerKey);
		if (emitterPtr < 0x10000)
		{
			return null;
		}

		if (!TryReadValue(mem, emitterPtr + OffEmitterIsPlaying, out byte isPlaying) || isPlaying == 0
			|| !TryReadValue(mem, emitterPtr + OffEmitterActiveStation, out ulong stationPtr) || stationPtr < 0x10000
			|| !TryReadValue(mem, stationPtr + OffStationMetadataPtr, out ulong metaPtr) || metaPtr < 0x10000
			|| !TryReadValue(mem, metaPtr + OffStationMetadataHash, out stationHash) || stationHash == 0)
		{
			return null;
		}

		return RadioStationCatalog.TryGetValue(stationHash, out string name) ? name : null;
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

	private static bool TryReadActiveMission(IMemoryAccessor mem, out uint missionHash, out string missionName, bool isPt)
	{
		missionHash = 0;
		missionName = null;

		if (cachedMissionPlaythroughAddr == 0 || cachedMissionContentIdAddr == 0)
		{
			return false;
		}

		if (TryReadMissionSlot(mem, cachedMissionPlaythroughAddr, cachedMissionContentIdAddr, out missionHash, out missionName, isPt))
		{
			return true;
		}

		return TryReadMissionSlot(
			mem,
			cachedMissionPlaythroughAddr + SecondaryMissionSlotDelta,
			cachedMissionContentIdAddr + SecondaryMissionSlotDelta,
			out missionHash,
			out missionName,
			isPt);
	}

	private static bool TryReadMissionSlot(IMemoryAccessor mem, ulong playthroughAddr, ulong contentIdAddr, out uint missionHash, out string missionName, bool isPt)
	{
		missionHash = 0;
		missionName = null;

		if (!TryReadValue(mem, playthroughAddr, out ulong playthroughId) || playthroughId == 0
			|| !TryReadValue(mem, contentIdAddr, out uint contentHash) || contentHash == 0)
		{
			return false;
		}

		missionHash = contentHash;
		if (MissionCatalog.TryGetValue(contentHash, out LocalizedLabel label))
		{
			missionName = label.Get(isPt);
		}
		return true;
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

	private static string ResolveActivity(uint activityHash, bool isPt)
	{
		switch (activityHash)
		{
			case ActivityRacing: return isPt ? "Corrida" : "Racing";
			case ActivityShopping: return isPt ? "Compras" : "Shopping";
			case 0: return null;
			default: return isPt ? "Em Atividade" : "In Activity";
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
		if (resolvedRunnerLogsDir)
		{
			return cachedRunnerLogsDir;
		}

		resolvedRunnerLogsDir = true;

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
