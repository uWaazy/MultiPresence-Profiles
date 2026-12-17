using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Text;
using System.Text.RegularExpressions;
using MultiPresenceProfiles.Common;

namespace MultiPresenceProfiles.Games.AssettoCorsaEvo;

public static class AcEvoProvider
{
	public const string CanonicalGameName = "Assetto Corsa EVO";
	public const string ProfileVersion = "v2";

	// SPageFileStaticEvo (#pragma pack(4), size 208 bytes = 0xD0)
	private const long OffStaticSmVersion = 0x00;        // char[15]
	private const long OffStaticAcVersion = 0x0F;        // char[15]
	private const long OffStaticSession = 0x20;          // int32 (-1=Unknown, 0=TimeAttack, 1=Race, 2=HotStint, 3=Cruise)
	private const long OffStaticSessionName = 0x24;      // char[33]
	private const long OffStaticIsOnline = 0x56;         // bool
	private const long OffStaticTrack = 0x88;            // char[33]
	private const long OffStaticTrackConfig = 0xA9;      // char[33]

	// SPageFileGraphicEvo (#pragma pack(4))
	private const long OffGraphPacketId = 0x00;          // int32
	private const long OffGraphStatus = 0x04;            // int32 (0=OFF, 1=REPLAY, 2=LIVE, 3=PAUSE)
	private const long OffGraphAirTempC = 0x75;          // int8
	private const long OffGraphTimeHours = 0xAC;         // int32 (0..23)
	private const long OffGraphTimeMinutes = 0xB0;       // int32 (0..59)
	private const long OffGraphCarLocation = 0x56C;      // int32 (0=Unassigned, 1=PitLane, 2=PitEntry, 3=PitExit, 4=Track)
	private const long OffGraphTotalLapCount = 0x950;    // int32
	private const long OffGraphCurrentPos = 0x954;       // uint32
	private const long OffGraphTotalDrivers = 0x958;     // uint32
	private const long OffGraphBestLapMs = 0x960;        // int32
	private const long OffGraphIsLastLap = 0x975;        // bool
	private const long OffGraphSessionState = 0x9AC;     // SMEvoSessionState (256 bytes)
	// Not read by v2: the diagnostic free-roam position sampler that used this offset
	// was not ported. Kept as layout documentation for future work.
	private const long OffGraphCarCoordinates = 0xC34;   // float[60][3] (world-space X/Y/Z)
	private const long OffSessPhaseName = 0x00;          // char[33]
	private const long OffSessTimeLeftStr = 0x21;        // char[15]
	private const long OffSessTimeLeftMs = 0x30;         // int32
	private const long OffSessTotalLap = 0x44;           // int32
	private const long OffSessCurrentLap = 0x48;         // int32
	private const long OffGraphBestLapStr = 0xAF4;       // timing_state.best_laptime char[15]
	private const long OffGraphCarModel = 0xC0E;         // char[33]
	private const long OffGraphIsInPitBox = 0xC2F;       // bool
	private const long OffGraphIsInPitLane = 0xC30;      // bool
	private const long OffGraphActiveCars = 0xF0C;       // uint8

	private static MemoryMappedFile staticFile;
	private static MemoryMappedViewAccessor staticView;
	private static MemoryMappedFile graphicsFile;
	private static MemoryMappedViewAccessor graphicsView;

	private static int lastPacketId = -1;
	private static int staleCounter;
	private static DateTime cachedModSeasonWriteUtc = DateTime.MinValue;
	private static string cachedModCarName;
	private static readonly Regex SeasonCarRegex = new Regex(@"content[\\/]cars[\\/]([A-Za-z0-9_\-]+)[\\/]", RegexOptions.IgnoreCase | RegexOptions.Compiled);
	private static readonly Regex SeasonPresetRegex = new Regex(@"presets[\\/]([A-Za-z0-9_\-]+)\.mechanicalcarpreset", RegexOptions.IgnoreCase | RegexOptions.Compiled);
	private static readonly Regex ModVersionParenRegex = new Regex(@"\s*\([^)]*\bv?\d+(?:\.\d+)+[^)]*\)\s*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

	private static readonly HashSet<string> UppercaseTokens = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
	{
		"GT", "GT2", "GT3", "GT4", "GTE", "GTR", "RS", "RSR", "AMG", "BMW", "M2", "M3", "M4", "M8",
		"GR86", "GR", "NSX", "V6", "V8", "V10", "V12", "EVO", "ST", "STI", "WRX", "CUP", "CS", "CSL",
		"SVJ", "STO", "S2000", "MX5", "ND", "NC", "NB", "NA", "ZL1", "Z06", "ZR1", "ACR", "DTM", "WTCR",
		"TCR", "LMP2", "LMP3", "LMH", "LMDH", "F1", "F2", "F3", "F4", "GP", "II", "III", "IV", "SC",
		"GTI", "GTD", "GTS", "TD", "TDI", "ABARTH", "VW", "MINI", "JCW", "SRT", "SS", "LT1", "1LE",
		"24H", "G87", "BTCC", "SF", "RB", "MCL", "AMR", "FW", "VF", "VCARB", "MAC"
	};

	private static readonly Dictionary<string, string> TrackCatalog = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
	{
		{ "spa", "Spa-Francorchamps" },
		{ "spa_francorchamps", "Spa-Francorchamps" },
		{ "circuit_de_spa_francorchamps", "Spa-Francorchamps" },
		{ "imola", "Imola" },
		{ "monza", "Monza" },
		{ "brands_hatch", "Brands Hatch" },
		{ "laguna_seca", "Laguna Seca" },
		{ "mount_panorama", "Mount Panorama" },
		{ "bathurst", "Mount Panorama" },
		{ "suzuka", "Suzuka" },
		{ "fuji", "Fuji Speedway" },
		{ "fuji_speedway", "Fuji Speedway" },
		{ "nurburgring", "Nürburgring" },
		{ "nordschleife", "Nürburgring Nordschleife" },
		{ "cota", "Circuit of the Americas" },
		{ "red_bull_ring", "Red Bull Ring" },
		{ "donington", "Donington Park" },
		{ "donington_park", "Donington Park" },
		{ "oulton_park", "Oulton Park" },
		{ "watkins_glen", "Watkins Glen" },
		{ "silverstone", "Silverstone" },
		{ "barcelona", "Circuit de Barcelona-Catalunya" },
		{ "kyalami", "Kyalami" },
		{ "misano", "Misano" },
		{ "mugello", "Mugello" },
		{ "vallelunga", "Vallelunga" },
		{ "zandvoort", "Zandvoort" },
		{ "zolder", "Zolder" },
		{ "hungaroring", "Hungaroring" },
		{ "paul_ricard", "Paul Ricard" },
		{ "snetterton", "Snetterton" },
		{ "valencia", "Valencia" },
		{ "eifel", "Eifel" }
	};

	public static bool Read(PresenceSnapshot snap, string lang = "en")
	{
		try
		{
			bool isPt = !string.IsNullOrEmpty(lang) && lang.StartsWith("pt", StringComparison.OrdinalIgnoreCase);
			bool isEs = !string.IsNullOrEmpty(lang) && lang.StartsWith("es", StringComparison.OrdinalIgnoreCase);

			if (!EnsureSharedMemoryOpen())
			{
				return SetMainMenu(snap, lang);
			}

			int packetId = graphicsView.ReadInt32(OffGraphPacketId);
			int status = graphicsView.ReadInt32(OffGraphStatus);

			if (packetId == lastPacketId && status == 2)
			{
				staleCounter++;
			}
			else
			{
				staleCounter = 0;
				lastPacketId = packetId;
			}

			string rawTrack = ReadUtf8String(staticView, OffStaticTrack, 33);
			if (status <= 0 || status > 3 || staleCounter > 5 || string.IsNullOrWhiteSpace(rawTrack))
			{
				return SetMainMenu(snap, lang);
			}

			int staticSession = staticView.ReadInt32(OffStaticSession);
			string rawSessionName = ReadUtf8String(staticView, OffStaticSessionName, 33);
			bool isOnline = staticView.ReadByte(OffStaticIsOnline) != 0;

			sbyte airTempC = graphicsView.ReadSByte(OffGraphAirTempC);
			int todHours = graphicsView.ReadInt32(OffGraphTimeHours);
			int todMinutes = graphicsView.ReadInt32(OffGraphTimeMinutes);

			int carLocation = graphicsView.ReadInt32(OffGraphCarLocation);
			int totalLapCount = graphicsView.ReadInt32(OffGraphTotalLapCount);
			uint currentPos = graphicsView.ReadUInt32(OffGraphCurrentPos);
			uint totalDrivers = graphicsView.ReadUInt32(OffGraphTotalDrivers);
			int bestLapMs = graphicsView.ReadInt32(OffGraphBestLapMs);
			bool isLastLap = graphicsView.ReadByte(OffGraphIsLastLap) != 0;

			string phaseName = ReadUtf8String(graphicsView, OffGraphSessionState + OffSessPhaseName, 33);
			string timeLeftStr = ReadUtf8String(graphicsView, OffGraphSessionState + OffSessTimeLeftStr, 15);
			int timeLeftMs = graphicsView.ReadInt32(OffGraphSessionState + OffSessTimeLeftMs);
			int sessionTotalLaps = graphicsView.ReadInt32(OffGraphSessionState + OffSessTotalLap);
			int sessionCurrentLap = graphicsView.ReadInt32(OffGraphSessionState + OffSessCurrentLap);
			string bestLapRawStr = ReadUtf8String(graphicsView, OffGraphBestLapStr, 15);

			string rawCarModel = ReadUtf8String(graphicsView, OffGraphCarModel, 33);
			bool isInPitBox = graphicsView.ReadByte(OffGraphIsInPitBox) != 0;
			bool isInPitLane = graphicsView.ReadByte(OffGraphIsInPitLane) != 0;
			byte activeCars = graphicsView.Capacity > OffGraphActiveCars ? graphicsView.ReadByte(OffGraphActiveCars) : (byte)0;

			string trackName = FormatTrackName(rawTrack);
			string carName = ResolveCarDisplayName(rawCarModel);
			string sessionName = ResolveSessionName(staticSession, rawSessionName, phaseName, lang);
			bool isFreeRoam = IsFreeRoamMode(staticSession, rawSessionName, phaseName);
			string bestLapText = ResolveBestLapText(bestLapMs, bestLapRawStr);

			string bestLabel = isPt ? "Melhor" : (isEs ? "Mejor" : "Best");
			string lapWord = isPt ? "Volta" : (isEs ? "Vuelta" : "Lap");
			string freeRoamLabel = isPt ? "Passeio Livre" : (isEs ? "Conducción Libre" : "Free Roam");

			int driverCount = (int)(totalDrivers > 0 && totalDrivers <= 200 ? totalDrivers : activeCars);
			string posText = "";
			if (currentPos > 0 && currentPos <= 200)
			{
				posText = driverCount > 1 ? $"P{currentPos}/{driverCount}" : $"P{currentPos}";
			}

			bool inPits = isInPitBox || isInPitLane || carLocation == 1;
			int displayLap = sessionCurrentLap > 0 ? sessionCurrentLap : Math.Max(1, totalLapCount + 1);
			bool hasLapCount = sessionTotalLaps > 0 && sessionTotalLaps < 1000;

			string timeOrLap;
			if (status == 1)
			{
				timeOrLap = "Replay";
			}
			else if (status == 3)
			{
				timeOrLap = isPt ? "Pausado" : (isEs ? "En pausa" : "Paused");
			}
			else if (isFreeRoam)
			{
				timeOrLap = null;
			}
			else if (inPits)
			{
				timeOrLap = isPt ? "Nos Boxes" : (isEs ? "En Boxes" : "In Pits");
			}
			else if (isLastLap && hasLapCount)
			{
				timeOrLap = isPt ? "Última Volta" : (isEs ? "Última Vuelta" : "Final Lap");
			}
			else if (hasLapCount)
			{
				timeOrLap = $"{lapWord} {displayLap}/{sessionTotalLaps}";
			}
			else if (timeLeftMs > 1000 && timeLeftMs < 86400000)
			{
				timeOrLap = FormatClock(timeLeftMs / 1000.0);
			}
			else if (!string.IsNullOrWhiteSpace(timeLeftStr) && timeLeftStr != "00:00:00" && timeLeftStr != "00:00")
			{
				timeOrLap = timeLeftStr;
			}
			else
			{
				timeOrLap = $"{lapWord} {displayLap}";
			}

			string modeLabel = isFreeRoam ? freeRoamLabel : (isOnline ? "Multiplayer" : "Single Player");
			string sessionAndMode = isFreeRoam
				? (string.Equals(sessionName, freeRoamLabel, StringComparison.OrdinalIgnoreCase)
					? freeRoamLabel
					: $"{freeRoamLabel} \u2022 {sessionName}")
				: $"{sessionName} \u2022 {modeLabel}";

			var line1Parts = new List<string>(6);
			if (isFreeRoam)
			{
				line1Parts.Add(freeRoamLabel);
				string freeRoamState = status == 3 || status == 1 ? timeOrLap : null;
				if (!string.IsNullOrWhiteSpace(freeRoamState))
				{
					line1Parts.Add(freeRoamState);
				}
				line1Parts.Add(isOnline ? ResolveFreeRoamServerLabel(rawSessionName) : "Single Player");
			}
			else
			{
				line1Parts.Add(sessionAndMode);
				if (!string.IsNullOrEmpty(posText))
				{
					line1Parts.Add(posText);
				}
				if (!string.IsNullOrEmpty(timeOrLap))
				{
					line1Parts.Add(timeOrLap);
				}
				if (!string.IsNullOrEmpty(bestLapText))
				{
					line1Parts.Add($"{bestLabel}: {bestLapText}");
				}
			}

			var tooltipParts = new List<string>(4) { trackName };
			if (todHours >= 0 && todHours <= 23 && todMinutes >= 0 && todMinutes <= 59 && (todHours > 0 || todMinutes > 0))
			{
				tooltipParts.Add($"{todHours:D2}:{todMinutes:D2}");
			}
			if (airTempC >= -30 && airTempC <= 70 && airTempC != 0)
			{
				tooltipParts.Add($"{airTempC}\u00B0C");
			}
			if (!string.IsNullOrEmpty(bestLapText))
			{
				tooltipParts.Add($"{bestLabel}: {bestLapText}");
			}

			snap.LargeImageText = $"{string.Join(" \u2022 ", tooltipParts)} \u2014 {CanonicalGameName}";

			snap.Details = string.Join(" | ", line1Parts);
			snap.State = !string.IsNullOrWhiteSpace(carName)
				? $"{carName} \u2022 {trackName}"
				: trackName;

			snap.Set("car", carName);
			snap.Set("track", trackName);
			snap.Set("session", sessionName);
			snap.Set("mode", modeLabel);
			snap.Set("best_lap", bestLapText ?? "");
			snap.Set("position", currentPos);
			snap.Set("num_cars", driverCount);
			snap.Set("lap", displayLap);
			return true;
		}
		catch
		{
			Reset();
			return false;
		}
	}

	public static void Reset()
	{
		try { staticView?.Dispose(); } catch { }
		try { staticFile?.Dispose(); } catch { }
		try { graphicsView?.Dispose(); } catch { }
		try { graphicsFile?.Dispose(); } catch { }
		staticView = null;
		staticFile = null;
		graphicsView = null;
		graphicsFile = null;
		lastPacketId = -1;
		staleCounter = 0;
		cachedModSeasonWriteUtc = DateTime.MinValue;
		cachedModCarName = null;
	}

	private static bool EnsureSharedMemoryOpen()
	{
		if (staticView != null && graphicsView != null)
		{
			return true;
		}

		Reset();

		// Open strictly Read-Only (never CreateOrOpen) so AC EVO never triggers its 3rd-party shared memory conflict check
		staticFile = TryOpenAny(new[] { @"Local\acevo_pmf_static", "acevo_pmf_static" });
		graphicsFile = TryOpenAny(new[] { @"Local\acevo_pmf_graphics", "acevo_pmf_graphics" });

		if (staticFile == null || graphicsFile == null)
		{
			Reset();
			return false;
		}

		try
		{
			staticView = staticFile.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
			graphicsView = graphicsFile.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
			if (staticView.Capacity < 0xC8 || graphicsView.Capacity < 0xC31)
			{
				Reset();
				return false;
			}
			return true;
		}
		catch
		{
			Reset();
			return false;
		}
	}

	private static MemoryMappedFile TryOpenAny(string[] names)
	{
		foreach (string name in names)
		{
			try
			{
				return MemoryMappedFile.OpenExisting(name, MemoryMappedFileRights.Read);
			}
			catch
			{
			}
		}
		return null;
	}

	private static bool SetMainMenu(PresenceSnapshot snap, string lang)
	{
		bool isPt = !string.IsNullOrEmpty(lang) && lang.StartsWith("pt", StringComparison.OrdinalIgnoreCase);
		bool isEs = !string.IsNullOrEmpty(lang) && lang.StartsWith("es", StringComparison.OrdinalIgnoreCase);
		snap.Details = isPt ? "No Menu Principal" : (isEs ? "En el Menú Principal" : "In Main Menu");
		snap.State = null;
		snap.LargeImageText = CanonicalGameName;
		return true;
	}

	private static string ReadUtf8String(MemoryMappedViewAccessor view, long offset, int maxBytes)
	{
		if (offset + maxBytes > view.Capacity)
		{
			return "";
		}
		byte[] buf = new byte[maxBytes];
		view.ReadArray(offset, buf, 0, maxBytes);
		int len = Array.IndexOf(buf, (byte)0);
		if (len < 0) len = maxBytes;
		if (len == 0) return "";
		return Encoding.UTF8.GetString(buf, 0, len).Trim();
	}

	private static string ResolveSessionName(int staticSession, string rawSessionName, string phaseName, string lang)
	{
		bool isPt = !string.IsNullOrEmpty(lang) && lang.StartsWith("pt", StringComparison.OrdinalIgnoreCase);
		bool isEs = !string.IsNullOrEmpty(lang) && lang.StartsWith("es", StringComparison.OrdinalIgnoreCase);

		if (staticSession == 3)
		{
			return isPt ? "Passeio Livre" : (isEs ? "Conducción Libre" : "Free Roam");
		}

		string[] candidates = new[] { rawSessionName, phaseName };
		foreach (string candidate in candidates)
		{
			if (string.IsNullOrWhiteSpace(candidate)) continue;
			string lower = candidate.ToLowerInvariant();
			if (lower.Contains("qual")) return isPt ? "Classificação" : (isEs ? "Clasificación" : "Qualifying");
			if (lower.Contains("pract")) return isPt ? "Treino Livre" : (isEs ? "Práctica Libre" : "Practice");
			if (lower.Contains("race")) return isPt ? "Corrida" : (isEs ? "Carrera" : "Race");
			if (lower.Contains("hotlap")) return "Hotlap";
			if (lower.Contains("hotstint") || lower.Contains("hot_stint") || lower.Contains("hot stint")) return "Hotstint";
			if (lower.Contains("time")) return "Time Attack";
			if (lower.Contains("drift")) return "Drift";
			if (IsFreeRoamText(candidate)) return isPt ? "Passeio Livre" : (isEs ? "Conducción Libre" : "Free Roam");
			if (lower.Contains("free")) return isPt ? "Treino Livre" : (isEs ? "Práctica Libre" : "Practice");
		}

		// ACEVO_SESSION_TYPE: 0=TIME_ATTACK, 1=RACE, 2=HOT_STINT, 3=CRUISE
		switch (staticSession)
		{
			case 0: return isPt ? "Treino Livre" : (isEs ? "Práctica Libre" : "Practice");
			case 1: return isPt ? "Corrida" : (isEs ? "Carrera" : "Race");
			case 2: return "Hotstint";
			default: return isPt ? "Na Pista" : (isEs ? "En Pista" : "On Track");
		}
	}

	private static bool IsFreeRoamMode(int staticSession, string rawSessionName, string phaseName)
	{
		return staticSession == 3 || IsFreeRoamText(rawSessionName) || IsFreeRoamText(phaseName);
	}

	private static bool IsFreeRoamText(string value)
	{
		if (string.IsNullOrWhiteSpace(value))
		{
			return false;
		}

		string normalized = value.Trim().ToLowerInvariant().Replace('_', ' ').Replace('-', ' ');
		return normalized.Contains("cruise")
			|| normalized.Contains("free roam")
			|| normalized.Contains("freeroam")
			|| normalized.Contains("open world");
	}

	private static string ResolveFreeRoamServerLabel(string rawSessionName)
	{
		if (string.IsNullOrWhiteSpace(rawSessionName))
		{
			return "Multiplayer";
		}

		string candidate = rawSessionName.Trim();
		string normalized = candidate.ToLowerInvariant().Replace('_', ' ').Replace('-', ' ');
		// The provider does not read a dedicated server-name field, so only use non-generic session names.
		if (normalized == "cruise"
			|| normalized == "free roam"
			|| normalized == "freeroam"
			|| normalized == "open world"
			|| normalized == "single player"
			|| normalized == "multiplayer"
			|| normalized == "online"
			|| normalized == "offline"
			|| normalized == "race"
			|| normalized == "practice"
			|| normalized == "qualifying"
			|| normalized == "time attack"
			|| normalized == "hot stint"
			|| normalized == "hotstint")
		{
			return "Multiplayer";
		}

		return candidate;
	}

	private static string FormatTrackName(string raw)
	{
		if (string.IsNullOrWhiteSpace(raw)) return "Track";
		string trimmed = raw.Trim();
		string key = trimmed.ToLowerInvariant().Replace(' ', '_').Replace('-', '_');

		if (TrackCatalog.TryGetValue(key, out string known))
		{
			return known;
		}

		foreach (var kv in TrackCatalog)
		{
			if (key.Contains(kv.Key))
			{
				return kv.Value;
			}
		}

		if (trimmed.Contains(" "))
		{
			return trimmed;
		}
		return PrettifySlug(trimmed);
	}

	private static string ResolveCarDisplayName(string rawCarModel)
	{
		bool isModPlaceholder = string.IsNullOrWhiteSpace(rawCarModel)
			|| rawCarModel.IndexOf("Modded Car", StringComparison.OrdinalIgnoreCase) >= 0;

		if (isModPlaceholder)
		{
			string modName = ResolveActiveModCarName();
			if (!string.IsNullOrWhiteSpace(modName))
			{
				return modName;
			}
		}

		return FormatCarName(rawCarModel);
	}

	private static string ResolveActiveModCarName()
	{
		try
		{
			string aceDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Saved Games", "ACE");
			string seasonPath = Path.Combine(aceDir, "last_season.seasondefinition");
			if (!File.Exists(seasonPath))
			{
				return null;
			}

			DateTime writeUtc = File.GetLastWriteTimeUtc(seasonPath);
			if (writeUtc == cachedModSeasonWriteUtc && !string.IsNullOrWhiteSpace(cachedModCarName))
			{
				return cachedModCarName;
			}

			byte[] bytes;
			using (var fs = new FileStream(seasonPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
			{
				int len = (int)Math.Min(fs.Length, 256 * 1024);
				bytes = new byte[len];
				int read = fs.Read(bytes, 0, len);
				if (read <= 0) return null;
			}

			string text = Encoding.ASCII.GetString(bytes);
			Match carMatch = SeasonCarRegex.Match(text);
			if (!carMatch.Success)
			{
				return null;
			}

			string carSlug = carMatch.Groups[1].Value.Trim();
			Match presetMatch = SeasonPresetRegex.Match(text);
			string presetName = presetMatch.Success ? presetMatch.Groups[1].Value.Trim() : null;

			string resolved = LookupModDisplayName(Path.Combine(aceDir, "mods"), carSlug, presetName);
			if (string.IsNullOrWhiteSpace(resolved))
			{
				resolved = FormatCarName(carSlug);
			}

			cachedModSeasonWriteUtc = writeUtc;
			cachedModCarName = resolved;
			return resolved;
		}
		catch
		{
			return cachedModCarName;
		}
	}

	private static string LookupModDisplayName(string modsDir, string carSlug, string presetName)
	{
		if (string.IsNullOrWhiteSpace(modsDir) || !Directory.Exists(modsDir))
		{
			return null;
		}

		string directJson = Path.Combine(modsDir, carSlug + ".json");
		if (File.Exists(directJson))
		{
			string found = ExtractDisplayNameFromModJson(directJson, presetName);
			if (!string.IsNullOrWhiteSpace(found))
			{
				return CleanModDisplayName(found);
			}
		}

		if (!string.IsNullOrWhiteSpace(presetName))
		{
			foreach (string jsonFile in Directory.GetFiles(modsDir, "*.json"))
			{
				try
				{
					string content = File.ReadAllText(jsonFile, Encoding.UTF8);
					if (content.IndexOf(presetName, StringComparison.OrdinalIgnoreCase) >= 0)
					{
						string found = ExtractDisplayNameFromJsonText(content, presetName);
						if (!string.IsNullOrWhiteSpace(found))
						{
							return CleanModDisplayName(found);
						}
					}
				}
				catch
				{
				}
			}
		}

		return null;
	}

	private static string ExtractDisplayNameFromModJson(string jsonPath, string presetName)
	{
		try
		{
			string content = File.ReadAllText(jsonPath, Encoding.UTF8);
			return ExtractDisplayNameFromJsonText(content, presetName);
		}
		catch
		{
			return null;
		}
	}

	private static string ExtractDisplayNameFromJsonText(string content, string presetName)
	{
		if (string.IsNullOrWhiteSpace(content)) return null;

		if (!string.IsNullOrWhiteSpace(presetName))
		{
			int presetIdx = content.IndexOf(presetName, StringComparison.OrdinalIgnoreCase);
			if (presetIdx >= 0)
			{
				Match mAfter = Regex.Match(content.Substring(presetIdx), "\"display_name\"\\s*:\\s*\"([^\"]+)\"");
				if (mAfter.Success)
				{
					return mAfter.Groups[1].Value.Trim();
				}
			}
		}

		Match m = Regex.Match(content, "\"display_name\"\\s*:\\s*\"([^\"]+)\"");
		return m.Success ? m.Groups[1].Value.Trim() : null;
	}

	private static string CleanModDisplayName(string raw)
	{
		if (string.IsNullOrWhiteSpace(raw)) return "";
		string s = ModVersionParenRegex.Replace(raw.Trim(), "").Trim();
		if (s.Contains("_") && !s.Contains(" "))
		{
			return FormatCarName(s);
		}
		return s;
	}

	private static string FormatCarName(string raw)
	{
		if (string.IsNullOrWhiteSpace(raw)) return "";
		string cleaned = raw.Trim();
		string[] prefixes = new[] { "ks_", "ace_", "cky_", "gp_" };
		foreach (string p in prefixes)
		{
			if (cleaned.StartsWith(p, StringComparison.OrdinalIgnoreCase))
			{
				cleaned = cleaned.Substring(p.Length);
				break;
			}
		}
		if (cleaned.Contains(" "))
		{
			return cleaned;
		}
		return PrettifySlug(cleaned);
	}

	private static string PrettifySlug(string raw)
	{
		string[] parts = raw.Replace('-', '_').Split(new[] { '_', ' ' }, StringSplitOptions.RemoveEmptyEntries);
		if (parts.Length == 0) return raw;

		var formatted = new List<string>(parts.Length);
		TextInfo ti = CultureInfo.InvariantCulture.TextInfo;
		foreach (string p in parts)
		{
			if (UppercaseTokens.Contains(p))
			{
				formatted.Add(p.ToUpperInvariant());
			}
			else if (p.Length <= 2 && char.IsDigit(p[0]))
			{
				formatted.Add(p.ToUpperInvariant());
			}
			else
			{
				formatted.Add(ti.ToTitleCase(p.ToLowerInvariant()));
			}
		}
		return string.Join(" ", formatted);
	}

	private static string ResolveBestLapText(int bestLapMs, string bestLapRawStr)
	{
		if (bestLapMs > 1000 && bestLapMs < 3600000)
		{
			TimeSpan ts = TimeSpan.FromMilliseconds(bestLapMs);
			return $"{(int)ts.TotalMinutes}:{ts.Seconds:D2}.{ts.Milliseconds:D3}";
		}

		if (!string.IsNullOrWhiteSpace(bestLapRawStr))
		{
			string s = bestLapRawStr.Trim();
			if (s.IndexOf(':') > 0
				&& !s.Contains("--")
				&& s != "0:00.000"
				&& s != "00:00.000"
				&& s != "00:00:000"
				&& !s.StartsWith("99:", StringComparison.Ordinal))
			{
				return s;
			}
		}

		return null;
	}

	private static string FormatClock(double totalSeconds)
	{
		if (totalSeconds < 0) totalSeconds = 0;
		TimeSpan ts = TimeSpan.FromSeconds(totalSeconds);
		if (ts.TotalHours >= 1)
		{
			return $"{(int)ts.TotalHours}:{ts.Minutes:D2}:{ts.Seconds:D2}";
		}
		return $"{ts.Minutes:D2}:{ts.Seconds:D2}";
	}
}
