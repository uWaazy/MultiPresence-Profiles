using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO.MemoryMappedFiles;
using System.Text;
using System.Text.RegularExpressions;
using MultiPresenceProfiles.Common;

namespace MultiPresenceProfiles.Games.LeMansUltimate;

public static class LeMansUltimateProvider
{
	public const string ProfileVersion = "v2";
	public const string GameName = "Le Mans Ultimate";
	public const string DiscordAppId = "1463577784394973392";

	private const string FallbackCarAsset = "lmu_logo_default";
	private const string MenuLogoAsset = "lmu_logo";
	private const int TruncatedModelLength = 29;

	private const int CarSecondsOnScreen = 10;
	private const int TrackSecondsOnScreen = 5;

	// LMUObjectOut (pack=4), offsets taken from the ctypes layout of pyLMUSharedMemory (LMU 1.5/1.6).
	private const long ScoringOffset = 1632;
	private const int ScoringInfoSize = 548;
	private const int ScoringStreamSizeBytes = 12;
	private const long VehScoringBase = ScoringOffset + ScoringInfoSize + ScoringStreamSizeBytes;
	private const int VehScoringStride = 584;
	private const int MaxVehicles = 104;

	private const int OffTrackName = 0;
	private const int OffSession = 64;
	private const int OffCurrentEt = 68;
	private const int OffEndEt = 76;
	private const int OffMaxLaps = 84;
	private const int OffNumVehicles = 104;
	private const int OffGamePhase = 108;

	private const int OffVehId = 0;
	private const int OffVehName = 36;
	private const int OffVehTotalLaps = 100;
	private const int OffVehIsPlayer = 196;
	private const int OffVehPlace = 199;
	private const int OffVehClass = 200;
	private const int OffVehFilename = 544;

	private const long TelemetryOffset = 128464;
	private const long TelemInfoBase = TelemetryOffset + 4;
	private const int TelemStride = 1888;
	private const int OffTelemId = 0;
	private const int OffTelemVehicleName = 32;
	private const int OffTelemVehicleModel = 796;

	private static MemoryMappedFile mappedFile;
	private static MemoryMappedViewAccessor accessor;
	private static double lastEt = -1.0;
	private static int staleCounter = 0;

	private sealed class CarEntry
	{
		public string Asset;
		public string Name;
		public Dictionary<string, string> YearVariants;

		public CarEntry(string asset, string name, Dictionary<string, string> yearVariants = null)
		{
			Asset = asset;
			Name = name;
			YearVariants = yearVariants;
		}
	}

	private sealed class KeywordEntry
	{
		public string[] Words;
		public string Asset;
		public string Name;

		public KeywordEntry(string asset, string name, params string[] words)
		{
			Words = words;
			Asset = asset;
			Name = name;
		}
	}

	private static readonly Dictionary<string, CarEntry> ModelTable = new Dictionary<string, CarEntry>
	{
		{ "aston martin valkyrie lmh", new CarEntry("car_aston_martin_valkyrie", "Aston Martin Valkyrie") },
		{ "toyota tr010", new CarEntry("car_toyota_gr010", "Toyota TR010") },
		{ "cadillac v-series.r", new CarEntry("car_cadillac_v_series_r", "Cadillac V-Series.R") },
		{ "bmw m hybrid v8", new CarEntry("car_bmw_m_hybrid_v8", "BMW M Hybrid V8") },
		{ "genesis gmr-001", new CarEntry("car_genesis_gmr001", "Genesis GMR-001") },
		{ "alpine a424", new CarEntry("car_alpine_a424", "Alpine A424") },
		{ "ferrari 499p", new CarEntry("car_ferrari_499p", "Ferrari 499P") },
		{ "peugeot 9x8", new CarEntry("car_peugeot_9x8", "Peugeot 9X8", new Dictionary<string, string> { { "2024", "car_peugeot_9x8_2024" } }) },
		{ "mclaren 720s lmgt3 evo", new CarEntry("car_mclaren_720s_gt3", "McLaren 720S LMGT3 Evo") },
		{ "chevrolet corvette z06 lmgt3.r", new CarEntry("car_corvette_z06_gt3", "Chevrolet Corvette Z06 LMGT3.R") },
		{ "ferrari 296 lmgt3 evo", new CarEntry("car_ferrari_296_gt3", "Ferrari 296 LMGT3 Evo") },
		{ "aston martin vantage amr lmgt3", new CarEntry("car_aston_martin_vantage_gt3", "Aston Martin Vantage AMR LMGT3") },
		{ "bmw m4 lmgt3", new CarEntry("car_bmw_m4_gt3", "BMW M4 LMGT3") },
		{ "mercedes-amg lmgt3", new CarEntry("car_mercedes_amg_gt3", "Mercedes-AMG LMGT3") },
		{ "ford mustang lmgt3", new CarEntry("car_ford_mustang_gt3", "Ford Mustang LMGT3") },
		{ "adess ad25 lmp3", new CarEntry("car_adess_03", "ADESS AD25 LMP3") },
		{ "lexus rcf lmgt3", new CarEntry("car_lexus_rcf_gt3", "Lexus RC F LMGT3") },
		{ "chevrolet camaro zl1", new CarEntry("car_nascar_zl1", "Chevrolet Camaro ZL1") },
		{ "nascar camaro zl1", new CarEntry("car_nascar_zl1", "Chevrolet Camaro ZL1") },
		{ "camaro zl1", new CarEntry("car_nascar_zl1", "Chevrolet Camaro ZL1") },
		{ "oreca 07", new CarEntry("car_oreca_07_2026", "Oreca 07 Gibson", new Dictionary<string, string> { { "2023", "car_oreca_07_2023" }, { "2024", "car_oreca_07_2024" } }) }
	};

	private static readonly KeywordEntry[] KeywordFallback =
	{
		new KeywordEntry("car_aston_martin_valkyrie", "Aston Martin Valkyrie", "valkyrie"),
		new KeywordEntry("car_toyota_gr010", "Toyota GR010", "gr010"),
		new KeywordEntry("car_toyota_gr010", "Toyota TR010", "tr010"),
		new KeywordEntry("car_cadillac_v_series_r", "Cadillac V-Series.R", "v-series"),
		new KeywordEntry("car_bmw_m_hybrid_v8", "BMW M Hybrid V8", "bmw", "hybrid"),
		new KeywordEntry("car_genesis_gmr001", "Genesis GMR-001", "genesis"),
		new KeywordEntry("car_alpine_a424", "Alpine A424", "a424"),
		new KeywordEntry("car_ferrari_499p", "Ferrari 499P", "499p"),
		new KeywordEntry("car_peugeot_9x8", "Peugeot 9X8", "9x8"),
		new KeywordEntry("car_porsche_963", "Porsche 963", "963"),
		new KeywordEntry("car_glickenhaus_007", "Glickenhaus SCG 007", "glickenhaus"),
		new KeywordEntry("car_isotta_fraschini", "Isotta Fraschini", "isotta"),
		new KeywordEntry("car_lamborghini_sc63", "Lamborghini SC63", "sc63"),
		new KeywordEntry("car_vanwall_680", "Vanwall Vandervell", "vanwall"),
		new KeywordEntry("car_ford_mustang_gt3", "Ford Mustang LMGT3", "mustang"),
		new KeywordEntry("car_mclaren_720s_gt3", "McLaren 720S LMGT3 Evo", "720s"),
		new KeywordEntry("car_mercedes_amg_gt3", "Mercedes-AMG LMGT3", "mercedes"),
		new KeywordEntry("car_bmw_m4_gt3", "BMW M4 LMGT3", "bmw", "m4"),
		new KeywordEntry("car_aston_martin_vantage_gte", "Aston Martin Vantage GTE", "vantage", "gte"),
		new KeywordEntry("car_aston_martin_vantage_gt3", "Aston Martin Vantage AMR LMGT3", "vantage"),
		new KeywordEntry("car_corvette_c8r_gte", "Chevrolet Corvette C8.R", "corvette", "c8"),
		new KeywordEntry("car_corvette_z06_gt3", "Chevrolet Corvette Z06 LMGT3.R", "corvette"),
		new KeywordEntry("car_ferrari_296_gt3", "Ferrari 296 LMGT3 Evo", "296"),
		new KeywordEntry("car_ferrari_488_gte", "Ferrari 488 GTE", "488"),
		new KeywordEntry("car_lamborghini_huracan_gt3", "Lamborghini Huracan GT3", "huracan"),
		new KeywordEntry("car_lexus_rcf_gt3", "Lexus RC F LMGT3", "lexus"),
		new KeywordEntry("car_porsche_911_rsr", "Porsche 911 RSR-19", "911", "rsr"),
		new KeywordEntry("car_porsche_911_gt3", "Porsche 911 GT3 R", "911"),
		new KeywordEntry("car_ginetta_g61", "Ginetta G61-LT-P325-Evo", "ginetta"),
		new KeywordEntry("car_ligier_js_p325", "Ligier JS P325", "ligier"),
		new KeywordEntry("car_duqueine_d09", "Duqueine D09 LMP3", "duqueine"),
		new KeywordEntry("car_adess_03", "ADESS AD25 LMP3", "adess"),
		new KeywordEntry("car_nascar_zl1", "Chevrolet Camaro ZL1", "camaro"),
		new KeywordEntry("car_nascar_zl1", "Chevrolet Camaro ZL1", "zl1"),
		new KeywordEntry("car_nascar_zl1", "Chevrolet Camaro ZL1", "nascar"),
		new KeywordEntry("car_nascar_zl1", "Chevrolet Camaro ZL1", "garage", "56"),
		new KeywordEntry("car_oreca_07_2026", "Oreca 07 Gibson", "oreca")
	};

	private static readonly KeyValuePair<string, CarEntry>[] CarFolderMap =
	{
		Folder("911gt3r_2024", "car_porsche_911_gt3", "Porsche 911 GT3 R"),
		Folder("alpine_a424_2024", "car_alpine_a424", "Alpine A424"),
		Folder("aston_martin_valkyrie_2025", "car_aston_martin_valkyrie", "Aston Martin Valkyrie"),
		Folder("aston_martin_vantage_amr_2023", "car_aston_martin_vantage_gte", "Aston Martin Vantage GTE"),
		Folder("bmw_m_hybrid_v8_2023", "car_bmw_m_hybrid_v8", "BMW M Hybrid V8"),
		Folder("bmw_m4_lmgt3_2023", "car_bmw_m4_gt3", "BMW M4 LMGT3"),
		Folder("cadillac_v-lmdh_2023", "car_cadillac_v_series_r", "Cadillac V-Series.R"),
		Folder("chevrolet_c8r_lm_2023", "car_corvette_c8r_gte", "Corvette C8.R"),
		Folder("corvette_z06gt3r_2023", "car_corvette_z06_gt3", "Corvette Z06 GT3.R"),
		Folder("ferrari_296gt3_2023", "car_ferrari_296_gt3", "Ferrari 296 LMGT3"),
		Folder("ferrari_488gte_lm_2023", "car_ferrari_488_gte", "Ferrari 488 GTE"),
		Folder("ferrari_499p_2023", "car_ferrari_499p", "Ferrari 499P"),
		Folder("ford_mustang_gt3_2024", "car_ford_mustang_gt3", "Ford Mustang LMGT3"),
		Folder("ginetta_g61evo_2025", "car_ginetta_g61", "Ginetta G61-LT-P325-Evo"),
		Folder("isotta_tipo6_2024", "car_isotta_fraschini", "Isotta Fraschini Tipo 6"),
		Folder("lamborghini_huracan_gt3_2024", "car_lamborghini_huracan_gt3", "Lamborghini Huracan GT3"),
		Folder("lamborghini_sc63_2024", "car_lamborghini_sc63", "Lamborghini SC63"),
		Folder("lexusrcf_gt3_2024", "car_lexus_rcf_gt3", "Lexus RC F LMGT3"),
		Folder("ligier_jsp325_2025", "car_ligier_js_p325", "Ligier JS P325"),
		Folder("mclaren_720sgt3evo_2023", "car_mclaren_720s_gt3", "McLaren 720S Evo"),
		Folder("mercedes_amggt3evo_2025", "car_mercedes_amg_gt3", "Mercedes-AMG LMGT3"),
		Folder("oreca_07_elms_2023", "car_oreca_07_2023", "Oreca 07 Gibson"),
		Folder("oreca_07_lm_2023", "car_oreca_07_2023", "Oreca 07 Gibson"),
		Folder("peugeot_9x8_2023", "car_peugeot_9x8", "Peugeot 9X8"),
		Folder("peugeot_9x8_2024", "car_peugeot_9x8_2024", "Peugeot 9X8 2024"),
		Folder("porsche_911rsr-19_2023", "car_porsche_911_rsr", "Porsche 911 RSR-19"),
		Folder("porsche_963_2023", "car_porsche_963", "Porsche 963"),
		Folder("sgc_007_2023", "car_glickenhaus_007", "Glickenhaus SCG 007"),
		Folder("toyota_gr10_2023", "car_toyota_gr010", "Toyota GR010-Hybrid"),
		Folder("vandervell_680_2023", "car_vanwall_680", "Vanwall Vandervell 680"),
		Folder("oreca_07_2026", "car_oreca_07_2026", "Oreca 07 Gibson 2025/2026"),
		Folder("vantage_amr_gt3evo_2024", "car_aston_martin_vantage_gt3", "Aston Martin Vantage GT3"),
		Folder("duqueine_d09_lmp3", "car_duqueine_d09", "Duqueine D09 LMP3"),
		Folder("duqueine_d09_p3", "car_duqueine_d09", "Duqueine D09 LMP3"),
		Folder("duqueine_d09", "car_duqueine_d09", "Duqueine D09 LMP3"),
		Folder("genesis_gmr_001", "car_genesis_gmr001", "Genesis GMR-001 Hypercar"),
		Folder("genesis_gmr-001", "car_genesis_gmr001", "Genesis GMR-001 Hypercar"),
		Folder("genesis_gmr001", "car_genesis_gmr001", "Genesis GMR-001 Hypercar"),
		Folder("genesis_hypercar", "car_genesis_gmr001", "Genesis GMR-001 Hypercar"),
		Folder("gmr_001_hypercar", "car_genesis_gmr001", "Genesis GMR-001 Hypercar"),
		Folder("gmr-001_hypercar", "car_genesis_gmr001", "Genesis GMR-001 Hypercar"),
		Folder("gmr001_hypercar", "car_genesis_gmr001", "Genesis GMR-001 Hypercar"),
		Folder("gmr_001", "car_genesis_gmr001", "Genesis GMR-001 Hypercar"),
		Folder("gmr-001", "car_genesis_gmr001", "Genesis GMR-001 Hypercar"),
		Folder("camaro_zl1", "car_nascar_zl1", "Chevrolet Camaro ZL1"),
		Folder("nascar_zl1", "car_nascar_zl1", "Chevrolet Camaro ZL1"),
		Folder("chevrolet_camaro", "car_nascar_zl1", "Chevrolet Camaro ZL1"),
		Folder("garage56", "car_nascar_zl1", "Chevrolet Camaro ZL1"),
		Folder("garage_56", "car_nascar_zl1", "Chevrolet Camaro ZL1")
	};

	private static readonly Regex SeriesSuffix = new Regex(":[A-Za-z0-9]+$", RegexOptions.Compiled);
	private static readonly Regex YearRegex = new Regex("\\b(20\\d{2})\\b", RegexOptions.Compiled);

	private static KeyValuePair<string, CarEntry> Folder(string folder, string asset, string name)
	{
		return new KeyValuePair<string, CarEntry>(folder, new CarEntry(asset, name));
	}

	public static bool Read(PresenceSnapshot snap)
	{
		try
		{
			if (accessor == null && !OpenSharedMemory())
			{
				return false;
			}

			byte[] trackBytes = new byte[64];
			accessor.ReadArray(ScoringOffset + OffTrackName, trackBytes, 0, 64);
			string rawTrackName = DecodeString(trackBytes);

			int session = accessor.ReadInt32(ScoringOffset + OffSession);
			double currentEt = accessor.ReadDouble(ScoringOffset + OffCurrentEt);
			double endEt = accessor.ReadDouble(ScoringOffset + OffEndEt);
			int maxLaps = accessor.ReadInt32(ScoringOffset + OffMaxLaps);
			int numVehicles = accessor.ReadInt32(ScoringOffset + OffNumVehicles);
			int gamePhase = accessor.ReadByte(ScoringOffset + OffGamePhase);

			if (currentEt == lastEt)
			{
				staleCounter++;
			}
			else
			{
				staleCounter = 0;
				lastEt = currentEt;
			}

			snap.DiscordAppId = DiscordAppId;

			if (staleCounter > 3 || numVehicles <= 0 || string.IsNullOrWhiteSpace(rawTrackName))
			{
				return SetMenu(snap);
			}

			int playerPlace = 1;
			int playerTotalLaps = 0;
			int playerId = 0;
			string rawEntryName = "";
			string rawVehicleClass = "";
			string rawVehFilename = "";
			bool playerFound = false;

			var vehicles = new List<Tuple<string, int, bool>>();

			int safeVehCount = Math.Min(numVehicles, MaxVehicles);
			for (int i = 0; i < safeVehCount; i++)
			{
				long vehOffset = VehScoringBase + ((long)i * VehScoringStride);
				if (vehOffset + VehScoringStride > accessor.Capacity)
				{
					break;
				}

				bool isPlayer = accessor.ReadBoolean(vehOffset + OffVehIsPlayer);
				byte place = accessor.ReadByte(vehOffset + OffVehPlace);
				string vClass = ReadFixedString(vehOffset + OffVehClass, 32);

				vehicles.Add(Tuple.Create(vClass, (int)place, isPlayer));

				if (isPlayer && !playerFound)
				{
					playerFound = true;
					playerPlace = place;
					playerTotalLaps = accessor.ReadInt16(vehOffset + OffVehTotalLaps);
					playerId = accessor.ReadInt32(vehOffset + OffVehId);
					rawEntryName = ReadFixedString(vehOffset + OffVehName, 64);
					rawVehicleClass = vClass;
					rawVehFilename = ReadFixedString(vehOffset + OffVehFilename, 32);
				}
			}

			if (!playerFound)
			{
				return SetMenu(snap);
			}

			int classCars = 0;
			int classPos = playerPlace;
			if (!string.IsNullOrWhiteSpace(rawVehicleClass))
			{
				int countInClass = 0;
				int higherInClass = 0;
				foreach (var v in vehicles)
				{
					if (string.Equals(v.Item1, rawVehicleClass, StringComparison.OrdinalIgnoreCase))
					{
						countInClass++;
						if (v.Item2 > 0 && v.Item2 < playerPlace)
						{
							higherInClass++;
						}
					}
				}
				if (countInClass > 0)
				{
					classCars = countInClass;
					classPos = higherInClass + 1;
				}
			}

			string entryName = SeriesSuffix.Replace(rawEntryName ?? "", "").Trim();
			string vehicleModel = ReadPlayerVehicleModel(playerId, rawEntryName);
			string vehicleYear = ExtractYear(entryName);

			ResolveCar(vehicleModel, vehicleYear, entryName, rawVehFilename, rawVehicleClass, out string carAsset, out string carName);

			string trackName = NormalizeTrackName(rawTrackName);
			string trackAsset = ResolveTrackAsset(trackName);

			string sessionName = ResolveSessionName(session);
			string posText = classCars > 0 && classPos > 0 ? $"P{classPos}/{classCars}" : $"P{playerPlace}";

			string timeOrLap;
			bool hasValidTimer = endEt > 0 && endEt < 172800;
			double timeLeft = hasValidTimer ? endEt - currentEt : 0;

			if (gamePhase == 0)
			{
				timeOrLap = "Waiting for session...";
			}
			else if (gamePhase == 1 || gamePhase == 2)
			{
				timeOrLap = "On the Grid";
			}
			else if (gamePhase == 3)
			{
				timeOrLap = "Formation Lap";
			}
			else if (gamePhase == 4)
			{
				timeOrLap = "Countdown";
			}
			else if (maxLaps > 0 && maxLaps < 1000)
			{
				int currentLap = Math.Max(1, playerTotalLaps + 1);
				int lapsLeft = Math.Max(0, maxLaps - currentLap + 1);
				timeOrLap = lapsLeft <= 1
					? "Final Lap"
					: $"Lap {currentLap}/{maxLaps}";
			}
			else if (hasValidTimer && timeLeft > 0)
			{
				timeOrLap = FormatClock(timeLeft);
			}
			else
			{
				int currentLap = Math.Max(1, playerTotalLaps + 1);
				timeOrLap = $"Lap {currentLap}";
			}

			snap.Details = $"{sessionName} | {posText} | {timeOrLap}";
			snap.State = $"Driving {carName} at {trackName}";

			// Same cycle as the LMU RPC app: the large image alternates car (10 s) and track (5 s);
			// the small image is reserved for driver badges, which the shared memory does not expose.
			long secondsNow = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
			bool hasTrackImage = !string.IsNullOrWhiteSpace(trackAsset) && !string.Equals(trackAsset, MenuLogoAsset, StringComparison.OrdinalIgnoreCase);
			bool showTrackLarge = hasTrackImage && (secondsNow % (CarSecondsOnScreen + TrackSecondsOnScreen)) >= CarSecondsOnScreen;

			if (showTrackLarge)
			{
				snap.LargeImageKey = trackAsset;
				snap.LargeImageText = trackName;
			}
			else
			{
				snap.LargeImageKey = !string.IsNullOrWhiteSpace(carAsset) ? carAsset : FallbackCarAsset;
				snap.LargeImageText = carName;
			}

			snap.SmallImageKey = null;
			snap.SmallImageText = null;

			snap.Set("car", carName);
			snap.Set("track", trackName);
			snap.Set("session", sessionName);
			snap.Set("position", playerPlace);
			snap.Set("class_position", classPos);
			snap.Set("lap", playerTotalLaps + 1);
			snap.Set("total_laps", maxLaps);
			snap.Set("time_left", FormatTime(timeLeft));

			return true;
		}
		catch (Exception)
		{
			Reset();
			return false;
		}
	}

	public static void Reset()
	{
		try
		{
			accessor?.Dispose();
			accessor = null;
			mappedFile?.Dispose();
			mappedFile = null;
		}
		catch { }
		lastEt = -1.0;
		staleCounter = 0;
	}

	private static bool OpenSharedMemory()
	{
		try
		{
			mappedFile = MemoryMappedFile.OpenExisting("LMU_Data", MemoryMappedFileRights.Read);
		}
		catch
		{
			try
			{
				mappedFile = MemoryMappedFile.OpenExisting(@"Local\LMU_Data", MemoryMappedFileRights.Read);
			}
			catch
			{
				return false;
			}
		}

		accessor = mappedFile.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
		return true;
	}

	private static bool SetMenu(PresenceSnapshot snap)
	{
		snap.Details = "In Main Menu";
		snap.State = null;
		snap.LargeImageKey = MenuLogoAsset;
		snap.LargeImageText = GameName;
		snap.SmallImageKey = null;
		snap.SmallImageText = null;
		return true;
	}

	private static string ReadPlayerVehicleModel(int playerId, string rawEntryName)
	{
		try
		{
			int active = accessor.ReadByte(TelemetryOffset);
			int count = Math.Min(active, MaxVehicles);
			for (int i = 0; i < count; i++)
			{
				long telemOffset = TelemInfoBase + ((long)i * TelemStride);
				if (telemOffset + TelemStride > accessor.Capacity)
				{
					break;
				}

				if (accessor.ReadInt32(telemOffset + OffTelemId) != playerId)
				{
					continue;
				}

				string telemName = ReadFixedString(telemOffset + OffTelemVehicleName, 64);
				if (!string.Equals(telemName, rawEntryName, StringComparison.Ordinal))
				{
					continue;
				}

				return ReadFixedString(telemOffset + OffTelemVehicleModel, 30);
			}
		}
		catch (Exception)
		{
		}

		return "";
	}

	private static string ReadFixedString(long offset, int length)
	{
		byte[] bytes = new byte[length];
		accessor.ReadArray(offset, bytes, 0, length);
		return DecodeString(bytes);
	}

	private static string DecodeString(byte[] bytes)
	{
		if (bytes == null || bytes.Length == 0) return "";
		int len = 0;
		while (len < bytes.Length && bytes[len] != 0) len++;
		return Encoding.UTF8.GetString(bytes, 0, len).Trim();
	}

	private static string FormatClock(double seconds)
	{
		int s = Math.Max(0, (int)seconds);
		int hours = s / 3600;
		int rem = s % 3600;
		int mins = rem / 60;
		int secs = rem % 60;
		return hours > 0 ? $"{hours}:{mins:D2}:{secs:D2}" : $"{mins:D2}:{secs:D2}";
	}

	private static string FormatTime(double seconds)
	{
		if (seconds <= 0) return "";
		return FormatClock(seconds);
	}

	private static string ResolveSessionName(int session)
	{
		switch (session)
		{
			case 0: return "Test Day";
			case 1:
			case 2:
			case 3:
			case 4: return "Practice";
			case 5:
			case 6:
			case 7:
			case 8: return "Qualifying";
			case 9: return "Warmup";
			case 10:
			case 11:
			case 12:
			case 13: return "Race";
			default: return "In Main Menu";
		}
	}

	private static string StripAccents(string text)
	{
		if (string.IsNullOrEmpty(text)) return "";
		string decomposed = text.Normalize(NormalizationForm.FormD);
		var sb = new StringBuilder(decomposed.Length);
		foreach (char c in decomposed)
		{
			if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
			{
				sb.Append(c);
			}
		}
		return sb.ToString().Normalize(NormalizationForm.FormC);
	}

	private static string NormalizeKey(string text)
	{
		return Regex.Replace(StripAccents(text), "\\s+", " ").Trim().ToLowerInvariant();
	}

	private static string ExtractYear(string entryName)
	{
		Match m = YearRegex.Match(entryName ?? "");
		return m.Success ? m.Groups[1].Value : "";
	}

	private static void ResolveCar(string model, string year, string entryName, string vehFile, string vehClass, out string asset, out string name)
	{
		if (!string.IsNullOrWhiteSpace(model))
		{
			string key = NormalizeKey(model);
			if (TryResolveFromModelTable(key, year, out asset, out name) || TryResolveFromKeywords(key, out asset, out name))
			{
				return;
			}

			asset = FallbackCarAsset;
			name = model.Trim();
			return;
		}

		string fname = (vehFile ?? "").ToLowerInvariant().Replace('\\', '/');
		if (fname.Length > 0)
		{
			foreach (var kv in CarFolderMap)
			{
				if (fname.Contains(kv.Key))
				{
					asset = kv.Value.Asset;
					name = kv.Value.Name;
					return;
				}
			}
		}

		string keyFallback = NormalizeKey($"{entryName} {vehFile}");
		if (TryResolveFromKeywords(keyFallback, out asset, out name))
		{
			return;
		}

		asset = FallbackCarAsset;
		name = !string.IsNullOrWhiteSpace(entryName) ? entryName : GameName;
	}

	private static bool TryResolveFromModelTable(string key, string year, out string asset, out string name)
	{
		asset = null;
		name = null;

		CarEntry entry;
		if (!ModelTable.TryGetValue(key, out entry) && Encoding.UTF8.GetByteCount(key) >= TruncatedModelLength)
		{
			foreach (var kv in ModelTable)
			{
				if (kv.Key.StartsWith(key, StringComparison.Ordinal))
				{
					entry = kv.Value;
					break;
				}
			}
		}

		if (entry == null)
		{
			return false;
		}

		asset = entry.Asset;
		name = entry.Name;
		string variant;
		if (entry.YearVariants != null && !string.IsNullOrEmpty(year) && entry.YearVariants.TryGetValue(year, out variant))
		{
			asset = variant;
		}
		return true;
	}

	private static bool TryResolveFromKeywords(string key, out string asset, out string name)
	{
		foreach (KeywordEntry entry in KeywordFallback)
		{
			bool all = true;
			foreach (string word in entry.Words)
			{
				if (!key.Contains(word))
				{
					all = false;
					break;
				}
			}

			if (all)
			{
				asset = entry.Asset;
				name = entry.Name;
				return true;
			}
		}

		asset = null;
		name = null;
		return false;
	}

	private static string NormalizeTrackName(string raw)
	{
		if (string.IsNullOrWhiteSpace(raw)) return "Le Mans";
		string s = raw.ToLowerInvariant();
		string[][] map =
		{
			new[] { "carlos pace", "Interlagos" },
			new[] { "interlagos", "Interlagos" },
			new[] { "algarve", "Portimão" },
			new[] { "portimao", "Portimão" },
			new[] { "portimão", "Portimão" },
			new[] { "enzo e dino", "Imola" },
			new[] { "imola", "Imola" },
			new[] { "monza", "Monza" },
			new[] { "sarthe", "Le Mans" },
			new[] { "le mans", "Le Mans" },
			new[] { "spa", "Spa-Francorchamps" },
			new[] { "francorchamps", "Spa-Francorchamps" },
			new[] { "sebring", "Sebring" },
			new[] { "bahrain", "Bahrain" },
			new[] { "fuji", "Fuji" },
			new[] { "cota", "COTA" },
			new[] { "americas", "COTA" },
			new[] { "qatar", "Qatar" },
			new[] { "lusail", "Qatar" },
			new[] { "silverstone", "Silverstone" },
			new[] { "paul ricard", "Paul Ricard" },
			new[] { "ricard", "Paul Ricard" },
			new[] { "barcelona", "Barcelona" },
			new[] { "catalunya", "Barcelona" },
			new[] { "daytona", "Daytona" },
			new[] { "laguna seca", "Laguna Seca" },
			new[] { "laguna", "Laguna Seca" },
			new[] { "road atlanta", "Road Atlanta" },
			new[] { "atlanta", "Road Atlanta" },
			new[] { "long beach", "Long Beach" },
			new[] { "watkins glen", "Watkins Glen" },
			new[] { "watkins", "Watkins Glen" },
			new[] { "indianapolis", "Indianapolis" },
			new[] { "indy", "Indianapolis" }
		};

		foreach (string[] pair in map)
		{
			if (s.Contains(pair[0]))
			{
				return pair[1];
			}
		}

		return raw;
	}

	private static string ResolveTrackAsset(string trackName)
	{
		string clean = StripAccents(trackName ?? "").ToLowerInvariant().Replace("'", "");
		if (clean.Contains("le mans") || clean.Contains("sarthe")) return "lemans-sarthe";
		if (clean.Contains("spa") || clean.Contains("francorchamps")) return "spa";
		if (clean.Contains("monza")) return "monza";
		if (clean.Contains("sebring")) return "sebring";
		if (clean.Contains("bahrain")) return "bahrain";
		if (clean.Contains("portimao") || clean.Contains("algarve")) return "portimao";
		if (clean.Contains("fuji")) return "fuji";
		if (clean.Contains("imola")) return "imola";
		if (clean.Contains("cota") || clean.Contains("americas")) return "cota";
		if (clean.Contains("interlagos") || clean.Contains("carlos pace")) return "interlagos";
		if (clean.Contains("qatar") || clean.Contains("lusail")) return "lusail";
		if (clean.Contains("silverstone")) return "silverstone";
		if (clean.Contains("ricard")) return "paulricard";
		if (clean.Contains("barcelona") || clean.Contains("catalunya")) return "barcelona-catalunya";
		if (clean.Contains("daytona")) return "daytona";
		if (clean.Contains("laguna")) return "laguna_seca";
		if (clean.Contains("atlanta")) return "roadatlanta";
		if (clean.Contains("long beach")) return "longbeach";
		if (clean.Contains("watkins")) return "watkins_glen";
		if (clean.Contains("indianapolis") || clean.Contains("indy")) return "indianapolis_road";
		return null;
	}
}
