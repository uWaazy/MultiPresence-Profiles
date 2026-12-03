-- PlayPresence.lua v2.0.0
-- Universal Real-Time Rich Presence bridge for eFootball PES 2021 & SP Football Life (Sider 7)
-- Exports live match scores, clock, match state, 25+ competitions, live standings, stadium,
-- season, BAL player position, and Master League manager to pes_rpc.json

local m = { version = "2.0.0" }
local ffi = ffi
local memory = memory
local match = match

local last_write = 0
local WRITE_INTERVAL = 1.0
local g_sider_dir = ".\\"

local BUILDS = {
    { nome = "CPY",   getter = 21719648, guard = "\x48\x8b\x05\xa9\xf3\x24\x02\xc3", owner = 0x3705e10, status = 0x3704e38 },
    { nome = "Steam", getter = 21742928, guard = "\x48\x8b\x05\xe9\x7c\x25\x02\xc3", owner = 0x3714240, status = 0x3713268 },
}

local LAYOUTS = {
    normal = {
        date = 0x1642a1c, count = 0xd0bcf4, regs = 0xc12e9c, rounds = 0xd65f64, events = 0xe9ff08,
        teams = 0xadf4bc, nteams = 0xd0bcec, maxregs = 300, maxteams = 3200,
    },
    cap = {
        date = 0x19115e4, count = 0x4877328, regs = 0x1f09830, rounds = 0x447ed20, events = 0x1f7cf10,
        teams = 0x193f170, nteams = 0x4877320, maxregs = 600, maxteams = 3200,
    },
}

local COMP_META = {
    ucl         = { name = "UEFA Champions League" },
    uel         = { name = "UEFA Europa League" },
    usc         = { name = "UEFA Super Cup" },
    euro        = { name = "UEFA Euro" },
    wc          = { name = "FIFA World Cup" },
    cwc         = { name = "FIFA Club World Cup" },
    lib         = { name = "CONMEBOL Libertadores" },
    suda        = { name = "CONMEBOL Sudamericana" },
    recopa      = { name = "CONMEBOL Recopa" },
    ca          = { name = "CONMEBOL Copa América" },
    acl         = { name = "AFC Champions League" },
    br_a        = { name = "Brasileirão Série A" },
    br_b        = { name = "Brasileirão Série B" },
    br_c        = { name = "Brasileirão Série C" },
    br_d        = { name = "Brasileirão Série D" },
    cdb         = { name = "Copa do Brasil" },
    ne          = { name = "Copa do Nordeste" },
    cverde      = { name = "Copa Verde" },
    supercopa   = { name = "Supercopa do Brasil" },
    paulistao   = { name = "Paulistão" },
    est         = { name = "Campeonato Estadual" },
    epl         = { name = "Premier League" },
    efl         = { name = "EFL Championship" },
    facup       = { name = "FA Cup" },
    laliga      = { name = "LaLiga EA Sports" },
    laliga2     = { name = "LaLiga Hypermotion" },
    cdr         = { name = "Copa del Rey" },
    seriea      = { name = "Serie A" },
    serieb      = { name = "Serie BKT" },
    coppaitalia = { name = "Coppa Italia" },
    bundesliga  = { name = "Bundesliga" },
    dfb         = { name = "DFB-Pokal" },
    ligue1      = { name = "Ligue 1" },
    ligue2      = { name = "Ligue 2 BKT" },
    cdf         = { name = "Coupe de France" },
    eredivisie  = { name = "Eredivisie" },
    knvb        = { name = "KNVB Beker" },
    ligapt      = { name = "Liga Portugal" },
    tacapt      = { name = "Taça de Portugal" },
    arg_lpf     = { name = "Liga Profesional" },
    arg_cup     = { name = "Copa Argentina" },
    friendly    = { name = "Friendly" },
}

local ESTADUAIS_MAP = {
    [201] = "Campeonato Alagoano",
    [202] = "Campeonato Amazonense",
    [203] = "Campeonato Baiano",
    [204] = "Campeonato Brasiliense",
    [205] = "Campeonato Carioca",
    [206] = "Campeonato Catarinense",
    [207] = "Campeonato Cearense",
    [208] = "Campeonato Gaúcho",
    [209] = "Campeonato Goiano",
    [210] = "Campeonato Maranhense",
    [211] = "Campeonato Mato-Grossense",
    [212] = "Campeonato Mineiro",
    [213] = "Campeonato Paraense",
    [214] = "Campeonato Paraibano",
    [215] = "Campeonato Paranaense",
    [216] = "Campeonato Pernambucano",
    [217] = "Paulistão",
    [218] = "Campeonato Piauiense",
    [219] = "Campeonato Potiguar",
    [220] = "Campeonato Sergipano",
    [228] = "Paulistão",
    [229] = "Paulistão A2",
    [230] = "Catarinense B",
}

local function resolve_competition(tid, rid)
    local id = tid or 0
    local r = rid or 0
    local b_id = id % 1024
    local b_r = r % 1024

    if id == 65535 and r == 0 then return "friendly", COMP_META.friendly.name end
    if id == 217 or id == 228 or r == 217 or r == 228 then return "paulistao", COMP_META.paulistao.name end
    if id == 229 or r == 229 then return "est", "Paulistão A2" end
    if id == 29 or id == 2077 or r == 29 then return "br_a", COMP_META.br_a.name end
    if id == 163 or id == 68 or r == 68 then return "br_b", COMP_META.br_b.name end
    if id == 67 or id == 54 or id == 199 or id == 1223 or id == 2247 or r == 67 or r == 199 then return "br_c", COMP_META.br_c.name end
    if id == 120 or id == 165 or (id >= 1144 and id <= 16504 and b_id == 120) or b_r == 120 then return "br_d", COMP_META.br_d.name end
    if id == 31 or id == 1055 or r == 31 then return "cdb", COMP_META.cdb.name end
    if id == 164 or id == 238 or (id >= 1188 and id <= 4260 and b_id == 164) or b_r == 164 then return "ne", COMP_META.ne.name end
    if id == 127 or id == 239 or b_r == 127 then return "cverde", COMP_META.cverde.name end
    if id == 132 or r == 132 then return "supercopa", COMP_META.supercopa.name end
    if id == 34 or id == 35 or id == 64 or b_id == 34 or b_r == 34 then return "wc", COMP_META.wc.name end
    if id == 1 or id == 47 or id == 48 or id == 145 or id == 146 or b_id == 145 or b_id == 47 or b_r == 145 or b_r == 47 then return "cwc", COMP_META.cwc.name end
    if id == 41 or id == 42 or b_id == 41 or b_r == 41 then return "euro", COMP_META.euro.name end
    if id == 43 or id == 104 or b_id == 104 or b_r == 104 or r == 43 then return "ca", COMP_META.ca.name end

    local est_id = ESTADUAIS_MAP[id] and id or (ESTADUAIS_MAP[r] and r or nil)
    if est_id then return "est", ESTADUAIS_MAP[est_id] end
    if (id >= 201 and id <= 235) or (r >= 201 and r <= 235) then return "est", COMP_META.est.name end

    if id == 8 or id == 9 or id == 10 or b_id == 8 or b_id == 9 or b_r == 8 or b_r == 9 or r == 10 then return "lib", COMP_META.lib.name end
    if id == 15 or id == 16 or b_id == 15 or b_r == 15 or r == 16 then return "suda", COMP_META.suda.name end
    if id == 97 or r == 97 then return "recopa", COMP_META.recopa.name end
    if id == 30 or r == 30 then return "arg_lpf", COMP_META.arg_lpf.name end
    if id == 59 or id == 92 or r == 59 or r == 92 then return "arg_cup", COMP_META.arg_cup.name end
    if id == 2 or id == 3 or id == 4 or b_id == 2 or b_id == 3 or b_r == 2 or b_r == 3 or r == 4 then return "ucl", COMP_META.ucl.name end
    if id == 5 or id == 6 or b_id == 5 or b_r == 5 or r == 6 then return "uel", COMP_META.uel.name end
    if id == 7 or r == 7 then return "usc", COMP_META.usc.name end
    if id == 17 or id == 86 or r == 17 then return "epl", COMP_META.epl.name end
    if id == 79 or id == 83 or r == 79 or r == 83 then return "efl", COMP_META.efl.name end
    if id == 23 or r == 23 then return "facup", COMP_META.facup.name end
    if id == 19 or id == 87 or r == 19 then return "laliga", COMP_META.laliga.name end
    if id == 80 or id == 84 or r == 80 or r == 84 then return "laliga2", COMP_META.laliga2.name end
    if id == 25 or r == 25 then return "cdr", COMP_META.cdr.name end
    if id == 18 or id == 89 or r == 18 then return "seriea", COMP_META.seriea.name end
    if id == 82 or id == 85 or r == 82 or r == 85 then return "serieb", COMP_META.serieb.name end
    if id == 24 or r == 24 then return "coppaitalia", COMP_META.coppaitalia.name end
    if id == 50 or id == 95 or r == 50 then return "bundesliga", COMP_META.bundesliga.name end
    if id == 53 or r == 53 then return "dfb", COMP_META.dfb.name end
    if id == 20 or id == 88 or r == 20 then return "ligue1", COMP_META.ligue1.name end
    if id == 81 or r == 81 then return "ligue2", COMP_META.ligue2.name end
    if id == 26 or r == 26 then return "cdf", COMP_META.cdf.name end
    if id == 21 or id == 90 or r == 21 then return "eredivisie", COMP_META.eredivisie.name end
    if id == 27 or r == 27 then return "knvb", COMP_META.knvb.name end
    if id == 22 or id == 91 or r == 22 then return "ligapt", COMP_META.ligapt.name end
    if id == 28 or r == 28 then return "tacapt", COMP_META.tacapt.name end
    if id == 55 or b_id == 55 or b_r == 55 then return "acl", COMP_META.acl.name end

    return "", ""
end

local GAME_MODE_MAP = {
    [0]  = "menu", [1]  = "menu", [2]  = "online", [3]  = "friendly",
    [4]  = "menu", [5]  = "menu", [6]  = "menu", [7]  = "menu",
    [8]  = "friendly", [9]  = "cup", [10] = "friendly", [11] = "friendly", [12] = "friendly",
    [13] = "edit", [14] = "edit",
    [15] = "cup", [16] = "cup", [17] = "cup", [18] = "league",
    [19] = "ml", [20] = "bal",
    [21] = "cup", [22] = "cup", [23] = "cup",
    [24] = "online", [25] = "online", [26] = "online", [27] = "online", [28] = "online", [29] = "online",
    [30] = "myclub", [31] = "myclub", [32] = "myclub", [33] = "myclub", [34] = "myclub",
    [35] = "myclub", [36] = "myclub", [37] = "myclub", [38] = "myclub", [39] = "myclub",
    [40] = "myclub", [41] = "myclub", [42] = "myclub", [43] = "myclub", [44] = "myclub",
    [45] = "menu", [46] = "menu", [47] = "menu", [48] = "menu", [49] = "menu",
    [50] = "online", [51] = "training", [52] = "training", [53] = "menu",
    [54] = "online", [55] = "online", [56] = "online", [57] = "online", [58] = "online",
    [59] = "online", [60] = "online",
}

local team_map = {
    [100] = "Manchester United", [101] = "Arsenal", [102] = "Chelsea", [103] = "Liverpool",
    [104] = "Leeds United", [105] = "West Ham", [106] = "Newcastle United", [107] = "Aston Villa",
    [108] = "Barcelona", [109] = "Real Madrid", [110] = "Valencia", [114] = "Paris Saint-Germain",
    [116] = "Ajax", [117] = "Feyenoord", [119] = "Internazionale", [121] = "AC Milan",
    [125] = "Roma", [127] = "Bayern München", [131] = "Celtic", [133] = "Olympiacos",
    [136] = "Vasco da Gama", [137] = "Palmeiras", [138] = "River Plate", [139] = "Boca Juniors",
    [172] = "Atlético de Madrid", [173] = "Manchester City", [177] = "Everton", [179] = "Tottenham",
    [204] = "Leicester City", [265] = "Sevilla", [274] = "Cruzeiro", [1245] = "Atlético Mineiro",
    [1246] = "Botafogo", [1247] = "Corinthians", [1248] = "Flamengo", [1249] = "Fluminense",
    [1250] = "Grêmio", [1252] = "Internacional", [1254] = "Santos", [1255] = "São Paulo",
    [1930] = "Athletico-PR", [1931] = "Coritiba", [1933] = "Goiás", [1936] = "Sport",
    [1937] = "Vitória", [2451] = "Atlético-GO", [2453] = "Bahia", [2459] = "Red Bull Bragantino",
    [5137] = "Juventude", [5142] = "Cuiabá", [5143] = "Fortaleza", [5145] = "Criciúma",
}

local coach_map = {}
local stadium_map = {}

local S = {
    base = 0,
    build = nil,
    L = nil,
    sys_status_addr = nil,
    sys_status_searched = false,
    global_ptr_addr = nil,
    global_ptr_searched = false,
    team_abbr_offset = nil,
    ram_teams_loaded_blk = 0,
    last_home_id = 0,
    last_away_id = 0,
    current_home = "",
    current_away = "",
    current_stadium = "",
    detected_mode_key = "menu",
    detected_player = "",
    detected_player_pos = -1,
    detected_bal_club = 0,
    detected_coach = "",
    match_state = "live",
    standings_cache_key = "",
    standings_pos = {},
    standings_round = 0,
    standings_root_tid = 0,
    standings_is_league = false,
    cal_season_cache_key = "",
    cal_is_single_year = nil,
}

local function clean_str(s)
    if not s or type(s) ~= "string" then return "" end
    local clean = string.match(s, "[^%z]*")
    if not clean then return "" end
    return (clean:gsub("^%s*(.-)%s*$", "%1"))
end

local function clean_team_display_name(nm)
    if not nm or nm == "" then return "" end
    nm = nm:gsub("%s*%([%s%a][%s%a][%s%a]?%s*%)%s*", " ")
    nm = nm:gsub("^%s+", ""):gsub("%s+$", ""):gsub("%s%s+", " ")
    return nm
end

local function clean_coach_name(raw)
    if not raw or type(raw) ~= "string" then return "" end
    raw = raw:gsub('^"', ""):gsub('"$', "")
    raw = raw:gsub("^[^\\]*\\", "")
    raw = raw:gsub("^[A-Z0-9]+%s*-%s*", "")
    raw = raw:gsub("%s+[vV]%d+.*$", "")
    raw = raw:gsub("%s+TERNO.*$", "")
    raw = raw:gsub("^%s+", ""):gsub("%s+$", "")
    return raw
end

local function clean_stadium_name(raw)
    if not raw or type(raw) ~= "string" then return "" end
    raw = raw:gsub('^"', ""):gsub('"$', "")
    raw = raw:gsub("%(%([^)]*%)%)", " ")
    raw = raw:gsub("%([^)]*%)", " ")
    raw = raw:gsub("^[^\\]*\\", "")
    raw = raw:gsub("%s%-%s*Est[aá]dio.*$", "")
    raw = raw:gsub("^%s+", ""):gsub("%s+$", ""):gsub("%s%s+", " ")
    return raw
end

local function escape_json(s)
    if not s or type(s) ~= "string" then return "" end
    return s:gsub("\\", "\\\\"):gsub('"', '\\"'):gsub("\n", " "):gsub("\r", "")
end

local function read_bytes(addr, n)
    if not memory or not memory.read or not addr or addr < 0x10000 then return nil end
    local b = memory.read(addr, n)
    if type(b) ~= "string" or #b ~= n then return nil end
    return b
end

local function read_u64(addr)
    local b = read_bytes(addr, 8)
    if not b then return nil end
    return tonumber(memory.unpack("u64", b))
end

local function read_u32(addr)
    local b = read_bytes(addr, 4)
    if not b then return nil end
    return tonumber(memory.unpack("u32", b))
end

local function read_u16(addr)
    local b = read_bytes(addr, 2)
    if not b then return nil end
    return tonumber(memory.unpack("u16", b))
end

local function u16_le(s, off)
    local b1, b2 = s:byte(off, off + 1)
    if not b1 then return 0 end
    return b1 + b2 * 256
end

local function u32_le(s, off)
    local b1, b2, b3, b4 = s:byte(off, off + 3)
    if not b1 then return 0 end
    return b1 + b2 * 256 + b3 * 65536 + b4 * 16777216
end

local function team_id_from_raw(raw)
    if not raw or raw == 0 or raw == 4294967295 then return nil end
    local t = math.floor(raw / 16384)
    if t > 0 and t < 262144 then return t end
    if raw > 0 and raw < 16384 then return raw end
    return nil
end

local function detect_exe_build_and_layout()
    if S.build and S.L then return end
    if not memory or not memory.get_process_info then return end
    local info = memory.get_process_info()
    if not info or not info.base then return end
    S.base = tonumber(ffi and ffi.cast("uintptr_t", info.base) or info.base) or 0
    if S.base < 0x10000 then return end

    for _, b in ipairs(BUILDS) do
        local g = read_bytes(S.base + b.getter, #b.guard)
        if g == b.guard then
            S.build = b
            S.global_ptr_addr = S.base + b.owner
            S.sys_status_addr = S.base + b.status
            break
        end
    end

    local p1 = read_u32(S.base + 0xaede84)
    local p2 = read_u32(S.base + 0xaed7b4)
    local is_cap = (p1 == 0x19115e4) or (p2 == 0x19115e4)
    S.L = is_cap and LAYOUTS.cap or LAYOUTS.normal
end

local function resolve_sys_status_ptr()
    if S.sys_status_addr then return S.sys_status_addr end
    detect_exe_build_and_layout()
    if S.sys_status_addr then return S.sys_status_addr end
    if S.sys_status_searched then return nil end
    S.sys_status_searched = true

    if memory and memory.search_process then
        local patterns = {
            "\x8b\x88\xf0\x00\x00\x00\x83\xc1\xe8\x83\xf9\x20\x0f\x87",
            "\x8b\x88\xf0\x00\x00\x00\x83\xf9\x27\x77\x10\x48\xb8\x00\x00\x00\x00\xd4\x00\x00\x00",
        }
        for _, pat in ipairs(patterns) do
            local addr = memory.search_process(pat)
            if addr then
                local call_bytes = read_bytes(addr - 5, 5)
                if call_bytes and call_bytes:byte(1) == 0xE8 then
                    local rel = tonumber(memory.unpack("i32", call_bytes:sub(2, 5)))
                    local fn = addr + rel
                    local fn_bytes = read_bytes(fn, 8)
                    if fn_bytes and fn_bytes:sub(1, 3) == "\x48\x8b\x05" and fn_bytes:byte(8) == 0xC3 then
                        local disp = tonumber(memory.unpack("i32", fn_bytes:sub(4, 7)))
                        S.sys_status_addr = fn + 7 + disp
                        return S.sys_status_addr
                    end
                end
            end
        end
    end
    return nil
end

local function resolve_global_ptr()
    if S.global_ptr_addr then return S.global_ptr_addr end
    detect_exe_build_and_layout()
    if S.global_ptr_addr then return S.global_ptr_addr end
    if not memory or not memory.read then return nil end

    for _, cand in ipairs({ 0x143705e10, 0x143714240 }) do
        local v = read_u64(cand)
        if v and v >= 0x10000 then
            S.global_ptr_addr = cand
            return S.global_ptr_addr
        end
    end
    return nil
end

local function get_career_ctx_and_blk()
    local gp = resolve_global_ptr()
    if not gp then return nil, nil end
    local ctx = read_u64(gp)
    if not ctx or ctx < 0x10000 then return nil, nil end
    local blk = read_u64(ctx + 0x48)
    if not blk or blk < 0x10000 then return ctx, nil end
    if not S.L then detect_exe_build_and_layout() end
    return ctx, blk
end

local function detect_game_mode_from_memory()
    local ptr_addr = resolve_sys_status_ptr()
    if not ptr_addr then return nil end
    local inst = read_u64(ptr_addr)
    if not inst or inst < 0x10000 then return nil end
    local gm = read_u32(inst + 0xF0)
    if not gm then return nil end
    return GAME_MODE_MAP[gm] or "menu"
end

local function load_static_databases(sider_dir)
    if not sider_dir then return end
    local base = sider_dir:gsub("/$", "\\")
    if base:sub(-1) ~= "\\" then base = base .. "\\" end

    local team_paths = {
        base .. "BMPES\\Servidor de Comentarios\\map_teams.txt",
        base .. "BMPES\\Servidor de Badge\\map_teams.txt",
        base .. "BMPES\\Servidor de Estadios\\map_teams.txt",
        base .. "content\\kit-server\\map.txt",
        base .. "content\\kits\\map.txt",
    }
    for _, p in ipairs(team_paths) do
        local f = io.open(p, "r")
        if f then
            for line in f:lines() do
                line = line:gsub("^\239\187\191", ""):gsub("^%s+", ""):gsub("%s+$", "")
                if line ~= "" and not line:match("^#") and not line:match("^;") then
                    local tid1, name1 = line:match('^(%d+)%s*,%s*"([^"]+)"')
                    if tid1 and name1 then
                        local id = tonumber(tid1)
                        if id and not team_map[id] then
                            local nm = name1:match("[^\\/]+$") or name1
                            nm = clean_team_display_name(nm)
                            if nm ~= "" then team_map[id] = nm end
                        end
                    else
                        local tid2, name2 = line:match("^(%d+)%s*,%s*[^,]*\\([^\\,]+)%.mp3")
                        if not name2 then
                            tid2, name2 = line:match("^(%d+)%s*,%s*[^,]*\\([^\\,]+)%.")
                        end
                        if tid2 and name2 then
                            local id = tonumber(tid2)
                            if id and not team_map[id] then
                                local nm = clean_team_display_name(name2)
                                if nm ~= "" then team_map[id] = nm end
                            end
                        end
                    end
                end
            end
            f:close()
        end
    end

    local coach_paths = {
        base .. "BMPES\\Servidor de Treinadores\\Real_Coach\\map.txt",
    }
    for _, cp in ipairs(coach_paths) do
        local cf = io.open(cp, "r")
        if cf then
            for line in cf:lines() do
                line = line:gsub("^%s+", ""):gsub("%s+$", "")
                if line ~= "" and not line:match("^#") and not line:match("^;") then
                    local tid, _, folder = line:match('^(%d+),%s*(%d+),%s*"([^"]+)"')
                    if tid and folder then
                        local id = tonumber(tid)
                        if id and not coach_map[id] then
                            local cname = clean_coach_name(folder)
                            if cname ~= "" then coach_map[id] = cname end
                        end
                    end
                end
            end
            cf:close()
        end
    end

    local stad_paths = {
        base .. "BMPES\\Servidor de Estadios\\map_teams.txt",
        base .. "content\\stadium-server\\map_teams.txt",
    }
    for _, sp in ipairs(stad_paths) do
        local sf = io.open(sp, "r")
        if sf then
            for line in sf:lines() do
                line = line:gsub("^\239\187\191", ""):gsub("^%s+", ""):gsub("%s+$", "")
                if line ~= "" and not line:match("^#") and not line:match("^;") then
                    local tid, _, sname = line:match("^%s*(%d+)%s*,%s*%d+%s*,%s*([^,\r\n]+)")
                    if tid and sname then
                        local id = tonumber(tid)
                        if id and not stadium_map[id] then
                            local clean = clean_stadium_name(sname)
                            if clean ~= "" then stadium_map[id] = clean end
                        end
                    end
                end
            end
            sf:close()
        end
    end
end

local function load_career_team_names_from_ram(blk)
    if not blk or not S.L then return end
    if S.ram_teams_loaded_blk == blk then return end
    local nt = read_u32(blk + S.L.nteams) or 0
    if nt <= 0 or nt > 10000 then return end
    S.ram_teams_loaded_blk = blk

    local max_scan = math.min(nt, S.L.maxteams or 3200)
    local TEAM_REC_SIZE = 0x690
    local CHUNK_TEAMS = 300
    for start_idx = 0, max_scan - 1, CHUNK_TEAMS do
        local n_read = math.min(CHUNK_TEAMS, max_scan - start_idx)
        local chunk = read_bytes(blk + S.L.teams + start_idx * TEAM_REC_SIZE, n_read * TEAM_REC_SIZE)
        if not chunk then break end
        local count = math.floor(#chunk / TEAM_REC_SIZE)
        for i = 0, count - 1 do
            local base_off = i * TEAM_REC_SIZE + 1
            local raw_id = u32_le(chunk, base_off)
            local tid = team_id_from_raw(raw_id)
            if tid then
                local nm = clean_str(chunk:sub(base_off + 4, base_off + 4 + 71))
                if #nm >= 2 then
                    team_map[tid] = clean_team_display_name(nm)
                end
            end
        end
    end
end

local function get_team_name(tid, fallback)
    if not tid or tid == 0 then return fallback or "" end
    if team_map[tid] then return team_map[tid] end
    return fallback or ("Team " .. tostring(tid))
end

local function detect_names_from_mis(ctx)
    if ctx and ctx.mis and ffi and memory then
        local mis_ptr = ctx.mis
        if mis_ptr then
            local p_cast = ffi.cast("char*", mis_ptr)
            if p_cast ~= nil then
                local ch = clean_team_display_name(clean_str(memory.read(p_cast + 0x13c, 0x46)))
                local ca = clean_team_display_name(clean_str(memory.read(p_cast + 0x690 + 0x13c, 0x46)))
                if ch ~= "" then S.current_home = ch end
                if ca ~= "" then S.current_away = ca end
            end
        end
    end
end

local function get_team_struct_addr(blk, team_raw)
    if not blk or not S.L or not team_raw or team_raw == 0 or team_raw == 0xffffffff then return nil end
    local idx = team_raw % 16384
    local nt = read_u32(blk + S.L.nteams)
    if nt and idx < nt then
        return blk + S.L.teams + idx * 0x690
    end
    return nil
end

local function is_national_team_struct(team_addr)
    if not team_addr then return false end
    local b = read_bytes(team_addr + 0x41c, 1)
    if b then return (b:byte(1) % 128) <= 4 end
    return false
end

local function get_team_full_from_struct(team_addr)
    if not team_addr then return "" end
    return clean_team_display_name(clean_str(read_bytes(team_addr + 0x04, 72)))
end

local function get_team_abbr_from_struct(team_addr)
    if not team_addr then return "" end
    local direct = clean_str(read_bytes(team_addr + 0x4a, 8))
    if direct:match("^[A-Z0-9][A-Z0-9][A-Z0-9]$") then return direct end
    if S.team_abbr_offset then
        local s = clean_str(read_bytes(team_addr + S.team_abbr_offset, 8))
        if s:match("^[A-Z0-9][A-Z0-9][A-Z0-9]$") then return s end
    end
    local buf = read_bytes(team_addr + 0x48, 0x1e8)
    if buf and #buf >= 8 then
        for i = 2, #buf - 4 do
            if buf:byte(i - 1) == 0 and buf:byte(i + 3) == 0 then
                local cand = buf:sub(i, i + 2)
                if cand:match("^[A-Z0-9][A-Z0-9][A-Z0-9]$") then
                    S.team_abbr_offset = 0x48 + (i - 1)
                    return cand
                end
            end
        end
    end
    return get_team_full_from_struct(team_addr)
end

local CALENDAR_YEAR_COMPS = {
    br_a = true, br_b = true, br_c = true, br_d = true,
    cdb = true, ne = true, cverde = true, supercopa = true,
    paulistao = true, est = true,
    lib = true, suda = true, recopa = true, ca = true,
    arg_lpf = true, arg_cup = true,
    wc = true, cwc = true, euro = true,
}

local SPLIT_YEAR_COMPS = {
    epl = true, efl = true, facup = true,
    laliga = true, laliga2 = true, cdr = true,
    seriea = true, serieb = true, coppaitalia = true,
    bundesliga = true, dfb = true,
    ligue1 = true, ligue2 = true, cdf = true,
    eredivisie = true, knvb = true,
    ligapt = true, tacapt = true,
    ucl = true, uel = true, usc = true,
}

local function detect_calendar_year_from_schedule(blk, user_tid)
    if not blk or not S.L then return nil end
    local cache_key = string.format("%x|%d", blk, user_tid or 0)
    if S.cal_season_cache_key == cache_key then
        return S.cal_is_single_year
    end
    S.cal_season_cache_key = cache_key
    S.cal_is_single_year = nil

    local days_buf = read_bytes(blk + S.L.date + 0x14, 365 * 16)
    if not days_buf then return nil end

    local cal_hits = 0
    local split_hits = 0
    for d = 0, 364 do
        local rid = u16_le(days_buf, d * 16 + 3)
        if rid > 0 and rid ~= 65535 then
            local ck = resolve_competition(0, rid)
            if ck ~= "" then
                if CALENDAR_YEAR_COMPS[ck] then
                    cal_hits = cal_hits + 1
                elseif SPLIT_YEAR_COMPS[ck] then
                    split_hits = split_hits + 1
                end
            end
        end
    end

    if cal_hits > 0 and cal_hits >= split_hits then
        S.cal_is_single_year = true
    elseif split_hits > 0 then
        S.cal_is_single_year = false
    end
    return S.cal_is_single_year
end

local function read_career_season(blk, comp_key, user_tid)
    if not blk or not S.L then return "" end
    local db = read_bytes(blk + S.L.date + 8, 4)
    if not db then return "" end
    local y = u16_le(db, 1)
    local mo = db:byte(3)
    if y < 1990 or y > 2150 or mo < 1 or mo > 12 then return "" end

    local effective_key = (comp_key and comp_key ~= "") and comp_key or ""
    if effective_key == "" and S.standings_root_tid and S.standings_root_tid > 0 then
        effective_key = resolve_competition(0, S.standings_root_tid)
    end
    if CALENDAR_YEAR_COMPS[effective_key] then
        return tostring(y)
    end
    if SPLIT_YEAR_COMPS[effective_key] then
        if mo >= 7 then
            return string.format("%d/%02d", y, (y + 1) % 100)
        else
            return string.format("%d/%02d", y - 1, y % 100)
        end
    end

    local is_single = detect_calendar_year_from_schedule(blk, user_tid)
    if is_single == true then
        return tostring(y)
    end

    if mo >= 7 then
        return string.format("%d/%02d", y, (y + 1) % 100)
    else
        return string.format("%d/%02d", y - 1, y % 100)
    end
end

local function detect_bal_player_from_memory(blk)
    if not blk then return "", -1, 0 end
    local rec_size = 0x17c
    local chunk_recs = 500
    for start_idx = 0, 29500, chunk_recs do
        local buf = read_bytes(blk + start_idx * rec_size, chunk_recs * rec_size)
        if not buf or #buf < rec_size then break end
        local count = math.floor(#buf / rec_size)
        for r = 0, count - 1 do
            local off = r * rec_size
            local pid = u32_le(buf, off + 0x31)
            if pid == 0 and (start_idx + r) > 0 then
                return "", -1, 0
            end
            if pid >= 0x70000000 and pid ~= 0xffffffff then
                local name_str = clean_str(buf:sub(off + 0x39, off + 0x38 + 61))
                local club_raw = u32_le(buf, off + 0x165)
                local pos_byte = buf:byte(off + 8) or 0
                local pos_id = math.floor(pos_byte / 16)
                if pos_id < 0 or pos_id > 12 then pos_id = -1 end
                if name_str ~= "" then
                    return name_str, pos_id, (club_raw ~= 0xffffffff) and club_raw or 0
                end
            end
        end
    end
    return "", -1, 0
end

local function read_sso_string(addr)
    local sso = read_bytes(addr, 32)
    if not sso then return "" end
    local len = tonumber(memory.unpack("u64", sso:sub(17, 24)))
    local cap = tonumber(memory.unpack("u64", sso:sub(25, 32)))
    if not len or not cap or len == 0 or len > cap or len > 64 then return "" end
    if cap >= 16 and cap < 4096 then
        local str_ptr = tonumber(memory.unpack("u64", sso:sub(1, 8)))
        if str_ptr and str_ptr >= 0x10000 then
            return clean_str(read_bytes(str_ptr, len))
        end
    elseif cap > 0 and cap < 16 then
        return clean_str(sso:sub(1, len))
    end
    return ""
end

local function read_ml_user_club_raw(blk)
    if not blk or not S.L then return 0 end
    local cal_flag = read_u32(blk + S.L.date + 0x0c)
    if cal_flag == 0 then
        local raw = read_u32(blk + S.L.date + 0x10)
        if raw and raw ~= 0 and raw ~= 0xffffffff and team_id_from_raw(raw) then
            return raw
        end
    end
    if S.L == LAYOUTS.normal then
        return read_u32(blk + 0x182d390) or 0
    end
    return 0
end

local function detect_ml_coach_from_memory(ctx, blk)
    if not ctx or not blk then return "" end

    local custom_name = read_sso_string(ctx + 0xb8)

    if S.L == LAYOUTS.normal then
        local nmgr = read_u32(blk + 0xd0bcf0) or 0
        local stride = 0x258

        -- Primary: look up the user club's actual assigned manager ID (team_struct + 0x290) in the career manager table
        local ml_raw = read_ml_user_club_raw(blk)
        local t_addr = get_team_struct_addr(blk, ml_raw)
        if t_addr and nmgr > 0 and nmgr <= 2000 then
            local team_mgr_id = read_u32(t_addr + 0x290)
            if team_mgr_id and team_mgr_id ~= 0 and team_mgr_id ~= 0xffffffff then
                local chunk_n = 200
                for start_i = 0, nmgr - 1, chunk_n do
                    local cnt = math.min(chunk_n, nmgr - start_i)
                    local buf = read_bytes(blk + 0xc4ca0c + start_i * stride, cnt * stride)
                    if not buf then break end
                    for j = 0, cnt - 1 do
                        local o = j * stride + 1
                        if u32_le(buf, o + 4) == team_mgr_id then
                            local flags = u32_le(buf, o + 0x38)
                            if flags and (flags % 128) == 0x63 and custom_name ~= "" then
                                return custom_name
                            end
                            local name = clean_str(buf:sub(o + 8, o + 53))
                            if name ~= "" then return name end
                        end
                    end
                end
            end
        end

        local career_type = read_u32(blk + 0x183789c)
        local mgr_idx = read_u16(blk + 0x182d388)
        local mgr_id = read_u32(blk + 0x182d38c)
        local mgr = nil

        if mgr_idx and mgr_idx ~= 0xfffd and mgr_idx ~= 0xfffe and mgr_idx ~= 0xffff then
            if mgr_idx >= 0x514 then
                mgr = blk + 0xd0ba90
            elseif career_type == 2 then
                mgr = blk + 0xc4ca0c + mgr_idx * stride
            else
                if nmgr > 0 and nmgr <= 2000 then
                    local chunk_n = 200
                    for start_i = 0, nmgr - 1, chunk_n do
                        local cnt = math.min(chunk_n, nmgr - start_i)
                        local buf = read_bytes(blk + 0xc4ca0c + start_i * stride, cnt * stride)
                        if not buf then break end
                        for j = 0, cnt - 1 do
                            local o = j * stride + 1
                            if u16_le(buf, o) == mgr_idx and (not mgr_id or mgr_id == 0 or u32_le(buf, o + 4) == mgr_id) then
                                mgr = blk + 0xc4ca0c + (start_i + j) * stride
                                break
                            end
                        end
                        if mgr then break end
                    end
                end
                if not mgr then
                    mgr = blk + 0xc4ca0c + mgr_idx * stride
                end
            end
        end

        if mgr then
            local flags = read_u32(mgr + 0x38)
            if flags and (flags % 128) == 0x63 and custom_name ~= "" then
                return custom_name
            end
            local name = clean_str(read_bytes(mgr + 8, 46))
            if name ~= "" then return name end
        end

        local custom_slot = clean_str(read_bytes(blk + 0xd0ba90 + 8, 46))
        if custom_slot ~= "" then return custom_slot end
    end

    if custom_name ~= "" then return custom_name end
    return ""
end

local function get_user_career_club_info(ctx, blk, mode_key, in_match)
    if not blk then return "", "", 0 end
    local club_raw = 0
    if mode_key == "ml" then
        club_raw = read_ml_user_club_raw(blk)
    elseif mode_key == "bal" then
        club_raw = S.detected_bal_club or 0
    else
        return "", "", 0
    end

    local active_raw = club_raw
    if in_match and ctx then
        local h = ctx.home_team or 0
        local a = ctx.away_team or 0
        local club_idx = (club_raw ~= 0) and (club_raw % 16384) or -1
        local h_is_club = (h ~= 0) and ((h % 16384) == club_idx)
        local a_is_club = (a ~= 0) and ((a % 16384) == club_idx)
        if not h_is_club and not a_is_club then
            local h_addr = get_team_struct_addr(blk, h)
            local a_addr = get_team_struct_addr(blk, a)
            if is_national_team_struct(h_addr) then active_raw = h
            elseif is_national_team_struct(a_addr) then active_raw = a end
        end
    end

    local t_addr = get_team_struct_addr(blk, active_raw)
    local club_tid = team_id_from_raw(active_raw) or 0
    if not t_addr then
        return "", (club_tid > 0 and get_team_name(club_tid, "") or ""), club_tid
    end
    local abbr = get_team_abbr_from_struct(t_addr)
    local full = get_team_full_from_struct(t_addr)
    if full == "" and club_tid > 0 then full = get_team_name(club_tid, "") end
    return abbr, full, club_tid
end

local function rank_table(tbl)
    local list = {}
    for tid, r in pairs(tbl) do
        list[#list + 1] = { id = tid, pts = r.pts, vit = r.vit, sg = r.sg, gp = r.gp }
    end
    table.sort(list, function(a, b)
        if a.pts ~= b.pts then return a.pts > b.pts end
        if a.vit ~= b.vit then return a.vit > b.vit end
        if a.sg ~= b.sg then return a.sg > b.sg end
        if a.gp ~= b.gp then return a.gp > b.gp end
        return a.id < b.id
    end)
    local pos_map = {}
    for idx, item in ipairs(list) do
        pos_map[item.id] = idx
    end
    return pos_map
end

local function add_result_to_table(tbl, h, a, hs, as)
    local rh = tbl[h]
    if not rh then rh = { pts = 0, vit = 0, sg = 0, gp = 0, jogos = 0 }; tbl[h] = rh end
    local ra = tbl[a]
    if not ra then ra = { pts = 0, vit = 0, sg = 0, gp = 0, jogos = 0 }; tbl[a] = ra end
    rh.gp = rh.gp + hs; rh.sg = rh.sg + (hs - as); rh.jogos = rh.jogos + 1
    ra.gp = ra.gp + as; ra.sg = ra.sg + (as - hs); ra.jogos = ra.jogos + 1
    if hs > as then
        rh.pts = rh.pts + 3; rh.vit = rh.vit + 1
    elseif as > hs then
        ra.pts = ra.pts + 3; ra.vit = ra.vit + 1
    else
        rh.pts = rh.pts + 1; ra.pts = ra.pts + 1
    end
end

local function read_career_ymd(blk)
    if not blk or not S.L or not S.L.date then return 0 end
    local dt = read_bytes(blk + S.L.date + 8, 4)
    if not dt or #dt < 4 then return 0 end
    local y = u16_le(dt, 1)
    local mo = dt:byte(3) or 0
    local da = dt:byte(4) or 0
    if y < 1990 or y > 2200 or mo < 1 or mo > 12 or da < 1 or da > 31 then return 0 end
    return y * 10000 + mo * 100 + da
end

local function resolve_stage_from_minfo(minfo)
    if minfo == 53 then return "final", "Final"
    elseif minfo == 52 then return "semi", "Semifinal"
    elseif minfo == 51 then return "quarter", "Quartas"
    elseif minfo == 50 then return "r16", "Oitavas"
    elseif minfo == 47 or minfo == 48 or minfo == 49 then return "ko", "Mata-Mata"
    end
    return "", ""
end

-- Computes league/group standings position & upcoming competition/stage from career RAM
local function compute_standings_snapshot(blk, target_tid, home_id, away_id, live_hs, live_as, in_match)
    if not blk or not S.L or (target_tid <= 0 and home_id <= 0) then
        return 0, 0, 0, 0
    end
    local cur_ymd = read_career_ymd(blk)
    local cache_key = string.format("%x|%d|%d|%d|%d|%d", blk, target_tid, home_id, away_id, cur_ymd, in_match and 1 or 0)
    if S.standings_cache_key ~= cache_key then
        S.standings_cache_key = cache_key
        S.standings_pos = {}
        S.standings_round = 0
        S.standings_root_tid = 0
        S.standings_stage_info = 0
        S.standings_is_league = false

        local reg_cnt = read_u32(blk + S.L.count) or 0
        if reg_cnt > 0 and reg_cnt <= (S.L.maxregs or 600) then
            local EVENT_STRIDE = 596
            local MAX_EVENTS = 13000
            local CHUNK = 500
            local target_root = 0
            local target_minfo = 0
            local best_next_ymd = 99999999
            local best_next_rid = 0
            local best_next_minfo = 0
            local all_ev = {}

            for base_i = 0, MAX_EVENTS - 1, CHUNK do
                local n_r = math.min(CHUNK, MAX_EVENTS - base_i)
                local raw = read_bytes(blk + S.L.events + base_i * EVENT_STRIDE, n_r * EVENT_STRIDE)
                if not raw then break end
                for j = 0, n_r - 1 do
                    local ei = base_i + j
                    local o = j * EVENT_STRIDE + 1
                    if u16_le(raw, o) == ei then
                        local pk = u32_le(raw, o + 4)
                        local root_rid = pk % 65536
                        local minfo = math.floor(pk / 65536) % 256
                        local rh = u32_le(raw, o + 20)
                        local ra = u32_le(raw, o + 24)
                        local h = team_id_from_raw(rh)
                        local a = team_id_from_raw(ra)
                        if h and a and h ~= a and root_rid > 0 and root_rid ~= 65535 then
                            local played = (math.floor(pk / 1073741824) % 2)
                            local hs = raw:byte(o + 28) or 0
                            local as = raw:byte(o + 31) or 0
                            local ey = u16_le(raw, o + 8)
                            local emo = raw:byte(o + 10) or 0
                            local eda = raw:byte(o + 11) or 0
                            local eymd = (ey >= 1990 and emo >= 1 and emo <= 12 and eda >= 1 and eda <= 31)
                                and (ey * 10000 + emo * 100 + eda) or 0

                            if in_match and home_id > 0 and away_id > 0 and ((h == home_id and a == away_id) or (h == away_id and a == home_id)) then
                                if played == 0 then
                                    target_root = root_rid
                                    target_minfo = minfo
                                end
                            elseif not in_match and target_tid > 0 and played == 0 and (h == target_tid or a == target_tid) and eymd > 0 then
                                if (cur_ymd == 0 or eymd >= cur_ymd) and eymd < best_next_ymd then
                                    best_next_ymd = eymd
                                    best_next_rid = root_rid
                                    best_next_minfo = minfo
                                end
                            end

                            all_ev[#all_ev + 1] = { rid = root_rid, minfo = minfo, h = h, a = a, played = played, hs = hs, as = as }
                        end
                    end
                end
            end

            if target_root == 0 and best_next_rid > 0 then
                target_root = best_next_rid
                target_minfo = best_next_minfo
            end

            if target_root == 0 and target_tid > 0 then
                local rid_counts = {}
                for _, ev in ipairs(all_ev) do
                    if ev.h == target_tid or ev.a == target_tid then
                        rid_counts[ev.rid] = (rid_counts[ev.rid] or 0) + 1
                    end
                end
                local best_cnt = 0
                for rid, cnt in pairs(rid_counts) do
                    if cnt > best_cnt then
                        best_cnt = cnt
                        target_root = rid
                    end
                end
            end

            if target_root > 0 then
                S.standings_root_tid = target_root
                S.standings_stage_info = target_minfo

                if target_minfo < 47 then
                    local tbl = {}
                    local played_total = 0
                    for _, ev in ipairs(all_ev) do
                        if ev.rid == target_root and ev.minfo < 47 then
                            if not tbl[ev.h] then tbl[ev.h] = { pts = 0, vit = 0, sg = 0, gp = 0, jogos = 0 } end
                            if not tbl[ev.a] then tbl[ev.a] = { pts = 0, vit = 0, sg = 0, gp = 0, jogos = 0 } end
                            if ev.played == 1 then
                                played_total = played_total + 1
                                add_result_to_table(tbl, ev.h, ev.a, ev.hs, ev.as)
                            end
                        end
                    end
                    local n_clubs = 0
                    for _ in pairs(tbl) do n_clubs = n_clubs + 1 end
                    if n_clubs >= 3 and n_clubs <= 36 and (played_total > 0 or in_match) then
                        S.standings_is_league = true
                        S.standings_base_tbl = tbl
                        S.standings_pos = rank_table(tbl)
                        local ref_t = tbl[target_tid] or tbl[home_id]
                        if ref_t then
                            S.standings_round = ref_t.jogos + (in_match and 1 or 0)
                        end
                    end
                end
            end
        end
    end

    if not S.standings_is_league or not S.standings_base_tbl then
        return 0, 0, 0, 0
    end

    local pos_map = S.standings_pos
    if in_match and home_id > 0 and away_id > 0 and S.standings_base_tbl[home_id] and S.standings_base_tbl[away_id] then
        local live_tbl = {}
        for tid, r in pairs(S.standings_base_tbl) do
            live_tbl[tid] = { pts = r.pts, vit = r.vit, sg = r.sg, gp = r.gp, jogos = r.jogos }
        end
        add_result_to_table(live_tbl, home_id, away_id, live_hs or 0, live_as or 0)
        pos_map = rank_table(live_tbl)
    end

    return pos_map[home_id] or 0, pos_map[away_id] or 0, pos_map[target_tid] or 0, S.standings_round or 0
end

local function write_presence(data)
    local tmp_dir = (os and os.getenv and (os.getenv("TEMP") or os.getenv("TMP"))) or "C:\\Windows\\Temp"
    if tmp_dir:sub(-1) == "\\" then tmp_dir = tmp_dir:sub(1, -2) end
    local sdir = g_sider_dir
    if sdir:sub(-1) ~= "\\" and sdir:sub(-1) ~= "/" then sdir = sdir .. "\\" end

    local targets = {
        sdir .. "pes_rpc.json",
        tmp_dir .. "\\pes_rpc.json",
    }

    local payload = string.format([[{
  "in_match": %s,
  "match_state": "%s",
  "home_name": "%s",
  "away_name": "%s",
  "home_score": %d,
  "away_score": %d,
  "pk_home_score": %d,
  "pk_away_score": %d,
  "user_side": "%s",
  "home_pos": %d,
  "away_pos": %d,
  "user_pos": %d,
  "round_num": %d,
  "period": %d,
  "clock_minutes": %d,
  "clock_seconds": %d,
  "added_minutes": %d,
  "comp_key": "%s",
  "tournament": "%s",
  "stage_key": "%s",
  "stage": "%s",
  "mode_key": "%s",
  "mode": "%s",
  "season": "%s",
  "stadium": "%s",
  "player": "%s",
  "player_pos_id": %d,
  "coach": "%s",
  "team_abbr": "%s",
  "team_name": "%s",
  "timestamp": %d
}]],
        data.in_match and "true" or "false",
        escape_json(data.match_state or "live"),
        escape_json(data.home_name or ""),
        escape_json(data.away_name or ""),
        data.home_score or 0,
        data.away_score or 0,
        data.pk_home_score or 0,
        data.pk_away_score or 0,
        escape_json(data.user_side or ""),
        data.home_pos or 0,
        data.away_pos or 0,
        data.user_pos or 0,
        data.round_num or 0,
        data.period or 1,
        data.clock_minutes or 0,
        data.clock_seconds or 0,
        data.added_minutes or 0,
        escape_json(data.comp_key or ""),
        escape_json(data.tournament or ""),
        escape_json(data.stage_key or ""),
        escape_json(data.stage or ""),
        escape_json(data.mode_key or "menu"),
        escape_json(data.mode or ""),
        escape_json(data.season or ""),
        escape_json(data.stadium or ""),
        escape_json(data.player or ""),
        data.player_pos_id or -1,
        escape_json(data.coach or ""),
        escape_json(data.team_abbr or ""),
        escape_json(data.team_name or ""),
        os.time()
    )

    for _, path in ipairs(targets) do
        local f = io.open(path, "w")
        if f then
            f:write(payload)
            f:close()
        end
    end
end

local function update_presence_state(ctx)
    local stats = (match and match.stats) and match.stats() or nil
    local c_ctx, blk = get_career_ctx_and_blk()
    if blk then
        load_career_team_names_from_ram(blk)
    end

    if ctx then
        if ctx.home_team and ctx.home_team ~= 0 then
            S.last_home_id = ctx.home_team
            S.current_home = get_team_name(S.last_home_id, S.current_home)
        end
        if ctx.away_team and ctx.away_team ~= 0 then
            S.last_away_id = ctx.away_team
            S.current_away = get_team_name(S.last_away_id, S.current_away)
        end
        if ctx.stadium_name and ctx.stadium_name ~= "" then
            S.current_stadium = clean_stadium_name(ctx.stadium_name)
        elseif S.current_stadium == "" and S.last_home_id > 0 and stadium_map[S.last_home_id] then
            S.current_stadium = stadium_map[S.last_home_id]
        end
        detect_names_from_mis(ctx)
    end

    local mem_mode = detect_game_mode_from_memory()
    if mem_mode then S.detected_mode_key = mem_mode end
    local mode_key = S.detected_mode_key or "menu"

    local in_match = (stats and stats.period and stats.period > 0) and true or false
    local team_abbr, team_name, user_tid = "", "", 0

    if mode_key == "bal" then
        S.detected_coach = ""
        if S.detected_player == "" or S.detected_bal_club == 0 then
            local pn, pp, pc = detect_bal_player_from_memory(blk)
            if pn ~= "" then S.detected_player = pn end
            if pp >= 0 then S.detected_player_pos = pp end
            if pc > 0 then S.detected_bal_club = pc end
        end
        team_abbr, team_name, user_tid = get_user_career_club_info(ctx, blk, mode_key, in_match)
    elseif mode_key == "ml" then
        S.detected_player = ""
        S.detected_player_pos = -1
        local live_coach = detect_ml_coach_from_memory(c_ctx, blk)
        if live_coach ~= "" then
            S.detected_coach = live_coach
        end
        team_abbr, team_name, user_tid = get_user_career_club_info(ctx, blk, mode_key, in_match)
    else
        S.detected_player = ""
        S.detected_player_pos = -1
        S.detected_coach = ""
    end

    if in_match then
        local tid = (ctx and ctx.tournament_id) or 65535
        local minfo = (ctx and ctx.match_info) or 0
        local stage_key, stage_txt = "", ""
        if minfo == 53 then stage_key = "final"; stage_txt = "Final: "
        elseif minfo == 52 then stage_key = "semi"; stage_txt = "Semifinal: "
        elseif minfo == 51 then stage_key = "quarter"; stage_txt = "Quartas: "
        elseif minfo == 50 then stage_key = "r16"; stage_txt = "Oitavas: " end

        local hs = stats.home_score or 0
        local as = stats.away_score or 0
        local pk_h = stats.pk_home_score or 0
        local pk_a = stats.pk_away_score or 0
        local mstate = S.match_state
        if (stats.period or 1) == 5 then mstate = "penalties" end

        local user_side = ""
        if user_tid > 0 then
            if user_tid == S.last_home_id then user_side = "home"
            elseif user_tid == S.last_away_id then user_side = "away" end
        end

        local hp, ap, up, rnum = compute_standings_snapshot(blk, user_tid, S.last_home_id, S.last_away_id, hs, as, true)
        local comp_key, comp_name = resolve_competition(tid, S.standings_root_tid or 0)
        if comp_name == "" then
            if mode_key == "cup" then comp_key = "cup"; comp_name = "Modo Copa"
            elseif mode_key == "league" then comp_key = "league"; comp_name = "Modo Liga"
            elseif tid ~= 65535 then comp_key = "comp"; comp_name = "Campeonato"
            else comp_key = "friendly"; comp_name = "Amistoso" end
        end
        local season = read_career_season(blk, comp_key, user_tid)

        write_presence({
            in_match = true,
            match_state = mstate,
            home_name = (S.current_home ~= "") and S.current_home or get_team_name(S.last_home_id, "Home"),
            away_name = (S.current_away ~= "") and S.current_away or get_team_name(S.last_away_id, "Away"),
            home_score = hs,
            away_score = as,
            pk_home_score = pk_h,
            pk_away_score = pk_a,
            user_side = user_side,
            home_pos = hp,
            away_pos = ap,
            user_pos = up,
            round_num = rnum,
            period = stats.period or 1,
            clock_minutes = stats.clock_minutes or 0,
            clock_seconds = stats.clock_seconds or 0,
            added_minutes = stats.added_minutes or 0,
            comp_key = comp_key,
            tournament = comp_name,
            stage_key = stage_key,
            stage = stage_txt,
            mode_key = mode_key,
            mode = (mode_key == "ml") and "Master Liga" or ((mode_key == "bal") and "Rumo ao Estrelato" or mode_key),
            season = season,
            stadium = S.current_stadium,
            player = S.detected_player,
            player_pos_id = S.detected_player_pos,
            coach = S.detected_coach,
            team_abbr = team_abbr,
            team_name = team_name,
        })
    else
        local _, _, up, rnum = compute_standings_snapshot(blk, user_tid, 0, 0, 0, 0, false)
        local menu_comp_key, menu_comp_name = "", ""
        local menu_stage_key, menu_stage_txt = "", ""
        if (mode_key == "ml" or mode_key == "bal") and (S.standings_root_tid or 0) > 0 then
            menu_comp_key, menu_comp_name = resolve_competition(0, S.standings_root_tid)
            menu_stage_key, menu_stage_txt = resolve_stage_from_minfo(S.standings_stage_info or 0)
        end
        local season = read_career_season(blk, menu_comp_key, user_tid)
        write_presence({
            in_match = false,
            match_state = "menu",
            home_name = "",
            away_name = "",
            home_pos = 0,
            away_pos = 0,
            user_pos = up,
            round_num = rnum,
            comp_key = menu_comp_key,
            tournament = menu_comp_name,
            stage_key = menu_stage_key,
            stage = menu_stage_txt,
            mode_key = mode_key,
            mode = (mode_key == "ml") and "Master Liga" or ((mode_key == "bal") and "Rumo ao Estrelato" or "Menu Principal"),
            season = season,
            stadium = "",
            player = S.detected_player,
            player_pos_id = S.detected_player_pos,
            coach = S.detected_coach,
            team_abbr = team_abbr,
            team_name = team_name,
        })
    end
end

function m.make_key(ctx, filename)
    if type(filename) ~= "string" then return end
    local fn = filename:gsub("/", "\\"):lower()
    if fn == "common\\script\\flow\\match\\matchhalftime.json" then
        S.match_state = "halftime"
    elseif fn == "common\\script\\flow\\match\\matchresult.json" then
        S.match_state = "fulltime"
    elseif fn == "common\\script\\flow\\match\\matchpause.json" then
        S.match_state = "paused"
    elseif fn == "common\\script\\flow\\match\\matchpostpause.json"
        or fn == "common\\script\\flow\\match\\matchposthalftime.json"
        or fn == "common\\script\\flow\\match\\matchsetup.json" then
        S.match_state = "live"
    end
end

function m.display_frame(ctx)
    local now = os.clock()
    if now - last_write >= WRITE_INTERVAL then
        last_write = now
        update_presence_state(ctx)
    end
end

function m.set_teams(ctx, home, away)
    S.match_state = "live"
    S.standings_cache_key = ""
    S.cal_season_cache_key = ""
    S.cal_is_single_year = nil
    S.current_stadium = ""
    if home and home ~= 0 then
        S.last_home_id = home
        S.current_home = get_team_name(home, "")
        if stadium_map[home] then S.current_stadium = stadium_map[home] end
    end
    if away and away ~= 0 then
        S.last_away_id = away
        S.current_away = get_team_name(away, "")
    end
    detect_names_from_mis(ctx)
end

function m.after_set_conditions(ctx)
    if ctx and ctx.stadium_name and ctx.stadium_name ~= "" then
        S.current_stadium = clean_stadium_name(ctx.stadium_name)
    end
    detect_names_from_mis(ctx)
end

function m.context_reset(ctx)
    S.match_state = "live"
    S.standings_cache_key = ""
    S.cal_season_cache_key = ""
    S.cal_is_single_year = nil
    S.current_stadium = ""
    S.detected_mode_key = "menu"
    S.detected_player = ""
    S.detected_player_pos = -1
    S.detected_coach = ""
    S.detected_bal_club = 0
    write_presence({
        in_match = false,
        match_state = "menu",
        mode_key = "menu",
        mode = "Menu Principal",
    })
end

function m.init(ctx)
    log("PlayPresence: module v2.0.0 initialized (multi-patch RAM + 25+ competitions + live standings + stadium).")
    if ctx and ctx.sider_dir then
        g_sider_dir = ctx.sider_dir
    end
    detect_exe_build_and_layout()
    load_static_databases(g_sider_dir)

    ctx.register("display_frame", m.display_frame)
    ctx.register("set_teams", m.set_teams)
    ctx.register("after_set_conditions", m.after_set_conditions)
    ctx.register("livecpk_make_key", m.make_key)
    ctx.register("context_reset", m.context_reset)
end

return m
