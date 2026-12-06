using Core.Models.Entities;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Core.Services
{
    /// <summary>
    /// Core domain service responsible for fetching, structuring, and parsing Arknights story content,
    /// timeline hierarchies, character operator records, and multimedia playback assets (BGM & PVs).
    /// </summary>
    public class StoryService
    {
        private readonly HttpClient _httpClient;
        private readonly CharacterService _characterService;
        private readonly ILogger<StoryService> _logger;

        // CDN Base URLs for visual and audio media assets (Routed through fast jsdelivr edge cache to bypass ISP restrictions)
        private const string AVATAR_CDN_BASE = "https://cdn.jsdelivr.net/gh/Aceship/Arknight-Images@main/avatars";
        private const string BG_MAIN_BANNER_BASE = "https://cdn.jsdelivr.net/gh/Aceship/Arknight-Images@main/ui/stage/banner/main";
        private const string CHAR_SPLASH_BASE = "https://cdn.jsdelivr.net/gh/Aceship/Arknight-Images@main/characters";
        private const string AVG_BG_CDN_BASE = "https://cdn.jsdelivr.net/gh/Aceship/Arknight-Images@main/avg/backgrounds";
        private const string AVG_IMAGE_CDN_BASE = "https://cdn.jsdelivr.net/gh/Aceship/Arknight-Images@main/avg/images";

        // Remote script repositories (YoStar EN & Upstream CN, jsdelivr first for speed & reliability)
        private static readonly string[] ScriptBaseUrls =
        [
            "https://cdn.jsdelivr.net/gh/Kengxxiao/ArknightsGameData_YoStar@main/en_US/gamedata/story",
            "https://cdn.jsdelivr.net/gh/Kengxxiao/ArknightsGameData@master/zh_CN/gamedata/story",
            "https://raw.githubusercontent.com/Kengxxiao/ArknightsGameData_YoStar/main/en_US/gamedata/story",
            "https://raw.githubusercontent.com/Kengxxiao/ArknightsGameData/master/zh_CN/gamedata/story"
        ];

        // Verified Official YouTube PV Video IDs
        private static readonly Dictionary<string, string> EventYouTubePvMap = new(StringComparer.OrdinalIgnoreCase)
        {
            ["1stact"] = "TT_MGp9HMxI",    // Grani and the Knights' Treasure
            ["act3d0"] = "fFj8hY8P2vU",     // Heart of Surging Flame
            ["act5d0"] = "jfBBEoJ_e4A",     // Code of Brawl
            ["act9d0"] = "jfBBEoJ_e4A",     // Code of Brawl
            ["act10d5"] = "em2_QcEDOn8",    // Children of Ursus
            ["act11d0"] = "kK3J8e6r1dQ",    // Twilight of Wolumonde
            ["act12side"] = "3r9Jz8R7j4A",  // Dossoles Holiday
            ["act13d5"] = "m0k6w28q-Sg",    // Maria Nearl
            ["act9mini"] = "eJ5ZJ039w8A",   // Pinus Sylvestris
            ["act13side"] = "s_6iLn-my9I",  // Darknights Memoir
            ["act14side"] = "5vX7k3R6j4A",  // Break the Ice
            ["act15d0"] = "7wDQi0jykwA",    // Mansfield Break
            ["act16side"] = "eB4l0U6d8rI",  // Guiding Ahead
            ["act17side"] = "1EhnnOeuSeE",  // Stultifera Navis
            ["act18d0"] = "7Xo9qR33b-s",    // A Walk in the Dust
            ["act18d3"] = "lxNAnlS2jLs",    // Under Tides
            ["act18side"] = "7M2K684E-d8",  // Lingering Echoes
            ["act19side"] = "Ud0JUffpWSs",  // Dorothy's Vision
            ["act20side"] = "7qS2N8P-OMQ",  // Near Light
            ["act21side"] = "OKNlnmqGd9A",  // Il Siracusano
            ["act25side"] = "SIFJorEsyyw",  // Lone Trail
            ["act27side"] = "bT_Z8d30rPQ",  // So Long, Adele
            ["act28side"] = "OKNlnmqGd9A",  // Il Siracusano
            ["act29side"] = "tL6_n1sK368",  // Zwillingstürme im Herbst
            ["act30side"] = "Q0jR1xK24gM",  // The Rides to Lake Silberneherze
            ["act31side"] = "J1d2kF8pLmQ",  // Here A People Sows
            ["act34side"] = "ptTcDSQF8nw",  // Babel
            ["act47side"] = "Hm1A6zLlmbk",  // Unrealized Realities
            ["act51side"] = "HfuqfIbl30g"   // People, A People
        };

        private readonly LoreVideoService _loreVideoService;

        // Canonical Audio CDN Base (Timo Beer Arknights Reader Mirror)
        private const string AUDIO_CDN_BASE = "https://arknights.timo.beer/game/en";

        // Dynamic + Seeded BGM Catalog (populates 400+ tracks from music.json & ost.json + baseline stems)
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (string Url, string Title)> BgmTracks = InitializeStaticBgmTracks();

        private static System.Collections.Concurrent.ConcurrentDictionary<string, (string Url, string Title)> InitializeStaticBgmTracks()
        {
            var dict = new System.Collections.Concurrent.ConcurrentDictionary<string, (string Url, string Title)>(StringComparer.OrdinalIgnoreCase);

            var seed = new (string Stem, string RelPath, string Title)[]
            {
                ("m_avg_normal", "avg/m_avg_normal_loop.mp3", "Rhodes Island (Normal)"),
                ("m_avg_calm", "avg/m_avg_calm_loop.mp3", "Rhodes Island (Calm)"),
                ("m_dia_path", "a001/m_dia_path_loop.mp3", "Path to Dawn"),
                ("m_dia_babel", "beta1_180603/m_dia_babel_loop.mp3", "Babel"),
                ("m_dia_darkness01", "beta1_180603/m_dia_darkness01_loop.mp3", "Darkness 01"),
                ("m_dia_darkness02", "beta1_180603/m_dia_darkness02_loop.mp3", "Darkness 02"),
                ("m_avg_plot", "act9d0d0/m_avg_plot_loop.mp3", "Plot"),
                ("m_avg_exciting01", "static/m_avg/m_avg_exciting01_loop.mp3", "Pursuit"),
                ("m_bat_chernobog", "act9d2d0/m_bat_chernobog_loop.mp3", "Boiling Blood"),
                ("m_avg_loneliness", "static/m_avg/m_avg_loneliness_loop.mp3", "Loneliness"),
                ("m_avg_distressed", "act9d0d0/m_avg_distressed_loop.mp3", "Distressed"),
                ("m_avg_nervous", "act9d0d0/m_avg_nervous_loop.mp3", "Nervous"),
                ("m_dia_street", "beta3_181101/m_dia_street_loop.mp3", "Street"),
                ("m_bat_indust", "beta1_180603/m_bat_indust_loop.mp3", "Indust"),
                ("m_dia_mist", "beta1_180603/m_dia_mist_loop.mp3", "Mist"),
                ("m_bat_epic", "beta1_180603/m_bat_epic_loop.mp3", "Epic"),
                ("m_avg_warm", "act9d0d0/m_avg_warm_loop.mp3", "Warm"),
                ("m_avg_drift", "act9d0d0/m_avg_drift_loop.mp3", "Drift"),
                ("m_avg_chenandwei", "act14d0d0/m_avg_chenandwei_loop.mp3", "Off to the Far Dusts"),
                ("m_sys_friend", "act11d0d0/m_sys_friend_loop.mp3", "Der Tag neigt sich"),
                ("m_sys_act12side", "act12side/m_sys_act12side_loop.mp3", "Dossoles Holiday"),
                ("m_bat_act13side_01", "act13side/m_bat_act13side_01_loop.mp3", "Darknights Memoir Battle"),
                ("m_bat_act17side_01", "act17side/m_bat_act17side_01_loop.mp3", "Under Tides Battle"),
                ("m_bat_act25side_01", "act25side/m_bat_act25side_01_loop.mp3", "Control's Wishes"),
                ("m_bat_act34side_01", "act34side/m_bat_act34side_01_loop.mp3", "Babel Requiem"),
                ("m_avg_dignified", "act9d0d0/m_avg_dignified_loop.mp3", "Dignified"),
                ("m_avg_relax", "act9d0d0/m_avg_relax_loop.mp3", "Relax"),
                ("m_dia_escape", "beta2_180603/m_dia_escape_loop.mp3", "Escape"),
                ("m_dia_newhope01", "beta3_181101/m_dia_newhope01_loop.mp3", "New Hope 01")
            };

            foreach (var (stem, relPath, title) in seed)
            {
                string url = $"{AUDIO_CDN_BASE}/audio/sound_beta_2/music/{relPath}";
                RegisterStemInDictionary(dict, stem, url, title);
            }

            return dict;
        }

        private static bool _bgmCatalogInitialized = false;
        private static readonly SemaphoreSlim _bgmCatalogLock = new(1, 1);

        public StoryService(HttpClient httpClient, CharacterService characterService, LoreVideoService loreVideoService, ILogger<StoryService> logger)
        {
            _httpClient = httpClient;
            _characterService = characterService;
            _loreVideoService = loreVideoService;
            _logger = logger;
        }

        #region Phase 1: Timeline Hierarchy Generation

        /// <summary>
        /// Retrieves the comprehensive 3-tier timeline hierarchy grouped by Act (Main Theme -> Linked Events -> Operator Records).
        /// </summary>
        public async Task<List<StoryActGroup>> GetTimelineHierarchyAsync()
        {
            _logger.LogInformation("[Story Timeline] Initializing 3-tier story timeline hierarchy generation.");

            var reviewTask = LoadOfficialStoryReviewDataAsync();
            var opsTask = _characterService.GetAllAsync();
            var bgmTask = EnsureBgmCatalogLoadedAsync();
            var loreVidTask = _loreVideoService.EnsureLoadedAsync();
            await Task.WhenAll(reviewTask, opsTask, bgmTask, loreVidTask);

            var (specialOps, publicAffairs) = await reviewTask;

            // Deduplicate: remove curated events that already belong to Acts 1, 2, and 3
            var curatedActEventIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                "act13side", "act9d0", "act17side", "act16side", "act11d0", "act30side", "act34side", "act28side", "act20side"
            };
            var filteredSpecialOps = specialOps.Where(ev => !curatedActEventIds.Contains(ev.Id)).ToList();
            var filteredPublicAffairs = publicAffairs.Where(ev => !curatedActEventIds.Contains(ev.Id)).ToList();

            var actGroups = new List<StoryActGroup>
            {
                BuildAct1Group(),
                BuildAct2Group(),
                BuildAct3Group(),
                BuildAct4Group(),
                new StoryActGroup
                {
                    ActId = "act_special_ops",
                    ActTitle = "Special Operation: Side Stories & Intermezzi (RECORDS_S)",
                    ActDescription = $"Complete catalog of {filteredSpecialOps.Count} canonical expeditions, intermezzi, and strategic operations across Terra (RECORDS_S).",
                    MainNodes = [],
                    LinkedEvents = filteredSpecialOps
                },
                new StoryActGroup
                {
                    ActId = "act_public_affairs",
                    ActTitle = "Public Affairs: Vignettes & Story Collections (RECORDS_P)",
                    ActDescription = $"Confidential personnel chronicles, psychological vignettes, and Doctor's pre-amnesia memory archives ({filteredPublicAffairs.Count} collections).",
                    MainNodes = [],
                    LinkedEvents = filteredPublicAffairs
                },
                BuildGameModesLoreGroup()
            };

            // Enrich linked Operator Records with live character metadata from CharacterService
            var allOps = await opsTask;
            var opLookup = allOps.ToDictionary(o => o.Id ?? string.Empty, StringComparer.OrdinalIgnoreCase);

            foreach (var act in actGroups)
            {
                foreach (var ev in act.LinkedEvents)
                {
                    foreach (var record in ev.ChildRecords)
                    {
                        if (!string.IsNullOrEmpty(record.RelatedOperatorId) &&
                            opLookup.TryGetValue(record.RelatedOperatorId, out var op))
                        {
                            record.RelatedOperatorName = op.Name;
                            record.RelatedOperatorAvatar = $"{AVATAR_CDN_BASE}/{op.Id}.png";
                        }
                    }
                }
            }

            EnrichStoryTreeMetadata(actGroups, await loreVidTask);

            _logger.LogInformation("[Story Timeline] Constructed {ActCount} acts with {MainCount} chapters and {EventCount} linked events.",
                actGroups.Count, actGroups.Sum(a => a.MainNodes.Count), actGroups.Sum(a => a.LinkedEvents.Count));

            return actGroups;
        }

        /// <summary>
        /// Retrieves personnel archives grouped by faction for operators who are not part of the main campaign.
        /// </summary>
        public async Task<List<FactionStoryArchive>> GetFactionStoryArchivesAsync()
        {
            _logger.LogInformation("[Story Record] Generating Faction Personnel Archives for independent operators.");

            var allOps = await _characterService.GetAllAsync();

            var groups = allOps
                .Where(o => !string.IsNullOrEmpty(o.NationId) 
                         && !string.IsNullOrWhiteSpace(o.Name) 
                         && o.Name != "???" 
                         && !o.Name.StartsWith("???"))
                .GroupBy(o => o.NationId!, StringComparer.OrdinalIgnoreCase)
                .OrderBy(g => g.Key)
                .Select(g => new FactionStoryArchive
                {
                    FactionId = g.Key,
                    FactionName = FormatFactionName(g.Key),
                    OperatorRecords = g.Select(op => new StoryNode
                    {
                        Id = $"record_{op.Id}",
                        Code = "RECORD",
                        Title = $"{op.Name}'s Archive",
                        SubTitle = $"Personnel Record: {op.Profession}",
                        Description = $"Personal chronicle and confidential medical profile of {op.Name} registered at Rhodes Island.",
                        NodeType = StoryNodeType.OperatorRecord,
                        RelatedFaction = g.Key,
                        RelatedOperatorId = op.Id,
                        RelatedOperatorName = op.Name,
                        RelatedOperatorAvatar = $"{AVATAR_CDN_BASE}/{op.Id}.png",
                        BannerUrl = $"{CHAR_SPLASH_BASE}/{op.Id}_1.png",
                        Episodes =
                        [
                            new StoryEpisodeInfo
                            {
                                StoryId = $"story_{op.Id}_1",
                                StoryCode = "Part 1",
                                StoryName = "Operator Record",
                                StoryGroup = "Personnel Record",
                                StoryPath = $"obt/memory/story_{(op.Id != null && op.Id.Contains('_') ? op.Id.Substring(op.Id.LastIndexOf('_') + 1).ToLowerInvariant() : (op.Id ?? "unknown").ToLowerInvariant())}_1_1"
                            }
                        ]
                    }).ToList()
                })
                .ToList();

            _logger.LogInformation("[Story Record] Assembled {FactionCount} faction archives containing {TotalRecords} operator records.",
                groups.Count, groups.Sum(g => g.OperatorRecords.Count));

            return groups;
        }

        #endregion

        #region Phase 2: Script Fetching & Dialogue Parsing

        /// <summary>
        /// Fetches the raw story script and parses all dialogue, tags, CGs, and BGM into a structured bundle.
        /// </summary>
        private static readonly Dictionary<string, string> WellKnownSpeakerMap = new(StringComparer.OrdinalIgnoreCase)
        {
            // Special story entities & NPCs
            ["Doctor"] = "npc_001_doctor",
            ["Dr. {@nickname}"] = "npc_001_doctor",
            ["Dr. {nickname}"] = "npc_001_doctor",
            ["PRTS"] = "char_504_rguard",
            ["Medic"] = "char_506_rmedic",
            ["RI Medic"] = "char_506_rmedic",
            ["Guard"] = "char_504_rguard",
            ["RI Guard"] = "char_504_rguard",
            ["Heavily-Armed Man"] = "char_504_rguard",
            ["Heavily-Armed Man (Guard)"] = "char_504_rguard",
            ["Reunion Member"] = "bavg_enemy_common",
            ["Reunion Soldier"] = "bavg_enemy_common",
            ["Reunion"] = "bavg_enemy_common",
            ["Ursus Guard"] = "char_508_aguard",
            ["Ace"] = "npc_007_ace",
            ["Closure"] = "npc_007_closure",
            ["Talulah"] = "npc_011_talula",
            ["Patriot"] = "npc_025_patriot",
            ["Wei Yenwu"] = "npc_2005_wywu",
            ["Fumizuki"] = "npc_2006_fmzuki",

            // Main & Recurring Operators
            ["Amiya"] = "char_002_amiya",
            ["Kal'tsit"] = "char_003_kalts",
            ["Dobermann"] = "char_130_doberm",
            ["Ch'en"] = "char_010_chen",
            ["Chen"] = "char_010_chen",
            ["Hoshiguma"] = "char_106_franka",
            ["Swire"] = "char_308_swire",
            ["Exusiai"] = "char_103_angel",
            ["Texas"] = "char_102_texas",
            ["Lappland"] = "char_140_whitmn",
            ["SilverAsh"] = "char_172_silver",
            ["Nearl"] = "char_148_nearl",
            ["Specter"] = "char_143_ghost",
            ["Skadi"] = "char_263_skadi",
            ["Gladiia"] = "char_472_pasngr",
            ["W"] = "char_113_cqbw",
            ["Ines"] = "char_4087_ines",
            ["Hoederer"] = "char_4088_hoeder",
            ["Theresa"] = "char_1033_theresa",
            ["Muelsyse"] = "char_242_otter",
            ["Siege"] = "char_112_siege",
            ["Gavial"] = "char_187_cchef",
            ["Tomimi"] = "char_411_tomimi",
            ["Eunectes"] = "char_416_zumama",
            ["Caper"] = "char_4100_caper",

            // Ave Mujica / BanG Dream & Recent Collab Operators
            ["Sakiko"] = "char_4182_oblvns",
            ["Sakiko Togawa"] = "char_4182_oblvns",
            ["丰川祥子"] = "char_4182_oblvns",
            ["祥子"] = "char_4182_oblvns",
            ["Oblivionis"] = "char_4182_oblvns",
            ["Morpheus"] = "npc_1942_1",
            ["莫菲丝"] = "npc_1942_1",
            ["Vigna"] = "char_290_vigna",
            ["红豆"] = "char_290_vigna",
            ["Bena"] = "char_369_bena",
            ["贝娜"] = "char_369_bena",
            ["Iris"] = "char_338_iris",
            ["爱丽丝"] = "char_338_iris",
            ["Umiri"] = "char_4186_tmoris",
            ["八幡海铃"] = "char_4186_tmoris",
            ["Wakabi"] = "char_4185_amoris",
            ["祐天寺若麦"] = "char_4185_amoris",
            ["FrostNova"] = "enemy_1042_frostd",
            ["霜星"] = "enemy_1042_frostd",
            ["Mephisto"] = "enemy_1507_mephi",
            ["梅菲斯特"] = "enemy_1507_mephi",
            ["Faust"] = "enemy_1508_faust",
            ["浮士德"] = "enemy_1508_faust",
            ["Crownslayer"] = "enemy_1502_crowns",
            ["弑君者"] = "enemy_1502_crowns",
            ["Skullshatterer"] = "enemy_1500_skulsr",
            ["碎骨"] = "enemy_1500_skulsr",
            ["Alex"] = "enemy_1500_skulsr",
            ["Big Bob"] = "enemy_1001_bigbo",
            ["大鲍勃"] = "enemy_1001_bigbo",
            ["Mudrock"] = "enemy_1511_mdrock",
            ["泥岩"] = "enemy_1511_mdrock",
            ["Mandragora"] = "enemy_1523_mandra",
            ["蔓德拉"] = "enemy_1523_mandra",
            ["Eblana"] = "enemy_1540_wdncr",
            ["爱布拉娜"] = "enemy_1540_wdncr",
            ["Kaschey"] = "npc_011_talula_black",
            ["Koschei"] = "npc_011_talula_black",
            ["Deathless Black Snake"] = "npc_011_talula_black",
            ["Nine"] = "npc_012_hunter",
            ["九"] = "npc_012_hunter",
            ["Misha"] = "char_504_rguard",
            ["米莎"] = "char_504_rguard",
            ["Outcast"] = "char_504_rguard",
            ["Misery"] = "char_504_rguard",
            ["Scout"] = "char_504_rguard",
            ["阿米娅"] = "char_002_amiya",
            ["凯尔希"] = "char_003_kalts",
            ["陈"] = "char_010_chen",
            ["博士"] = "npc_001_doctor"
        };

        // Pre-compiled static Regex instances for high-speed script parsing
        private static readonly Regex NameRegex = new(@"\[name=""([^""]+)""\]", RegexOptions.Compiled);
        private static readonly Regex CharClearRegex = new(@"\[Character(?:\([^)]*fadetime=[^)]*\)|\s*)\]", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex CharslotClearRegex = new(@"\[charslot(?:\(\s*\)|\s*)\]", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex BgRegex = new(@"\[Background\([^)]*image=""([^""]+)""", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex MusicRegex = new(@"\[PlayMusic\([^)]*key=""([^""]+)""", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex MusicIntroRegex = new(@"\[PlayMusic\([^)]*intro=""([^""]+)""", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex ShakeRegex = new(@"\[CameraShake(?:[^\]]*)\]", RegexOptions.Compiled);
        private static readonly Regex FadeRegex = new(@"\[(Blocker|Fade|ScreenFade)(?:[^\]]*)\]", RegexOptions.Compiled);
        private static readonly Regex ImageTagRegex = new(@"\[Image\([^)]*image=""([^""]+)""", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex DecisionOptionsRegex = new(@"\[Decision\([^)]*options=""([^""]+)""", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex DecisionValuesRegex = new(@"values=""([^""]+)""", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex PredicateRefsRegex = new(@"\[Predicate\([^)]*references=""([^""]*)""", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex CharSlotName1Regex = new(@"name=""([^""]+)""", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex CharSlotName2Regex = new(@"name2=""([^""]+)""", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex CharSlotFocusRegex = new(@"focus=(-?\d+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        private static readonly Regex BracketTagStripRegex = new(@"\[[^\]]+\]", RegexOptions.Compiled);
        private static readonly Regex CharIdCleanRegex = new(@"(char_\d+_[a-zA-Z0-9]+)", RegexOptions.Compiled);

        // L1 In-Memory Caches for parsed story bundles and operator name-to-ID map
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, StoryScriptBundle> _bundleCache = new(StringComparer.OrdinalIgnoreCase);
        private static Dictionary<string, string>? _opByNameCache;

        private async Task<Dictionary<string, string>> GetOperatorByNameMapAsync()
        {
            if (_opByNameCache != null && _opByNameCache.Count > 0)
            {
                return _opByNameCache;
            }

            var allOps = await _characterService.GetAllAsync();
            var opByName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var op in allOps)
            {
                if (!string.IsNullOrEmpty(op.Name) && !string.IsNullOrEmpty(op.Id))
                {
                    opByName.TryAdd(op.Name, op.Id);
                }
            }

            if (opByName.Count > 0)
            {
                _opByNameCache = opByName;
            }
            return opByName;
        }

        /// <summary>
        /// Pre-fetches and caches a story script bundle in the background without blocking the caller.
        /// </summary>
        public void PrefetchStoryScript(string? storyId, string? storyPath, string? title = null)
        {
            if (string.IsNullOrWhiteSpace(storyId) || string.IsNullOrWhiteSpace(storyPath)) return;
            string cacheKey = $"{storyId}|{storyPath}";
            if (_bundleCache.ContainsKey(cacheKey)) return;

            _ = Task.Run(async () =>
            {
                try
                {
                    await GetStoryScriptAsync(storyId, storyPath, title);
                }
                catch { }
            });
        }

        public async Task<StoryScriptBundle> GetStoryScriptAsync(string storyId, string? storyPath = null, string? title = null)
        {
            string bundleCacheKey = $"{storyId}|{storyPath ?? ""}";
            if (_bundleCache.TryGetValue(bundleCacheKey, out var cachedBundle) && cachedBundle.Lines.Count > 0)
            {
                if (!string.IsNullOrEmpty(title))
                {
                    cachedBundle.Title = title;
                }
                _logger.LogInformation("[Story RAM Cache Hit] Instant return for StoryId: '{StoryId}' ({Lines} lines)", storyId, cachedBundle.TotalLines);
                return cachedBundle;
            }

            _logger.LogInformation("[Story Parser] Requesting story script. StoryId: '{StoryId}', Path: '{Path}'", storyId, storyPath);

            bool isStage0_0 = storyId == "0_0" || (storyPath?.Contains("0_welcome_to_guide") ?? false);

            // Launch script fetch, summary fetch, and operator lookup in parallel
            var scriptTask = !string.IsNullOrEmpty(storyPath)
                ? TryFetchScriptTextAsync(storyPath)
                : Task.FromResult(string.Empty);

            var afterScriptTask = isStage0_0
                ? TryFetchScriptTextAsync("obt/guide/beg/2_guide_to_home")
                : Task.FromResult(string.Empty);

            var summaryTask = (!isStage0_0 && !string.IsNullOrEmpty(storyPath))
                ? TryFetchInfoTextAsync(storyPath)
                : Task.FromResult(string.Empty);

            var opMapTask = GetOperatorByNameMapAsync();
            var bgmTask = EnsureBgmCatalogLoadedAsync();

            await Task.WhenAll(scriptTask, afterScriptTask, summaryTask, opMapTask, bgmTask);

            string scriptText = await scriptTask;

            // For Stage 0-0 (Awakening), combine Before Operation (0_welcome_to_guide) & After Operation (2_guide_to_home) matching wiki.gg
            if (isStage0_0)
            {
                var afterScript = await afterScriptTask;
                if (!string.IsNullOrWhiteSpace(afterScript))
                {
                    scriptText += "\r\n[Dialog]\r\n<─── After Operation ───>\r\n" + afterScript;
                }
            }

            // Fallback generation if network or file is not found
            bool isFallback = false;
            if (string.IsNullOrWhiteSpace(scriptText))
            {
                _logger.LogWarning("[Story Parser Warning] Remote script unavailable for '{StoryId}'. Generating curated profile script.", storyId);
                scriptText = GenerateCuratedFallbackScript(storyId, title);
                isFallback = true;
            }

            var bundle = ParseScript(scriptText, storyId, title ?? "Story Narrative");

            // Curated canon summaries from [uc]info or fallback for key stages
            if (isStage0_0)
            {
                bundle.Summary = "In the heart of Chernobog, a young girl awakens the person within the coffin – the Doctor. The girl, named Amiya, tries to explain the situation to the Doctor, but the Reunion Movement suddenly attacks them at this time.";
            }
            else if (!string.IsNullOrEmpty(storyPath))
            {
                var infoSummary = await summaryTask;
                if (!string.IsNullOrWhiteSpace(infoSummary))
                {
                    bundle.Summary = infoSummary.Trim();
                }
            }

            // Enrich each dialogue line with the exact avatar of the SPEAKER
            try
            {
                var opByName = await opMapTask;

                foreach (var line in bundle.Lines)
                {
                    if (string.IsNullOrWhiteSpace(line.SpeakerName)) continue;

                    string? opId = null;
                    if (opByName.TryGetValue(line.SpeakerName, out var foundId))
                    {
                        opId = foundId;
                    }
                    else if (WellKnownSpeakerMap.TryGetValue(line.SpeakerName, out var wellKnownId))
                    {
                        opId = wellKnownId;
                    }

                    if (!string.IsNullOrEmpty(opId))
                    {
                        if (opId.StartsWith("enemy_", StringComparison.OrdinalIgnoreCase))
                        {
                            line.SpeakerAvatarUrl = $"https://cdn.jsdelivr.net/gh/Aceship/Arknight-Images@main/enemy/{opId}.png";
                        }
                        else
                        {
                            line.SpeakerAvatarUrl = $"{AVATAR_CDN_BASE}/{opId}.png";
                        }
                    }
                }

                // Populate characters appearing showcase (filtered to named characters only)
                bundle.CharactersAppearing = bundle.Lines
                    .Where(l => !string.IsNullOrWhiteSpace(l.SpeakerName) && IsValidCharacterName(l.SpeakerName))
                    .GroupBy(l => l.SpeakerName!, StringComparer.OrdinalIgnoreCase)
                    .Select(g => new StoryCharacterShowcase
                    {
                        Name = g.Key,
                        AvatarUrl = g.FirstOrDefault(x => !string.IsNullOrEmpty(x.SpeakerAvatarUrl))?.SpeakerAvatarUrl
                    })
                    .ToList();
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "[Story Parser] Error enriching speaker avatars.");
            }

            if (!isFallback && bundle.Lines.Count > 0)
            {
                _bundleCache[bundleCacheKey] = bundle;
            }

            _logger.LogInformation("[Story Parser] Successfully parsed {Count} dialogue lines for '{StoryId}'.", bundle.TotalLines, storyId);

            return bundle;
        }

        /// <summary>
        /// Core parser that processes raw Arknights script tags into structured dialogue lines.
        /// </summary>
        public StoryScriptBundle ParseScript(string rawScript, string storyId, string title)
        {
            _logger.LogDebug("[Story Parser] Parsing raw script text (Length: {Length} characters).", rawScript?.Length ?? 0);

            var bundle = new StoryScriptBundle
            {
                StoryId = storyId,
                Title = title
            };

            if (string.IsNullOrWhiteSpace(rawScript))
            {
                return bundle;
            }

            var lines = rawScript.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);

            string? currentSpeaker = null;
            string? currentBg = null;
            string? previousEmittedBg = null;
            string? currentBgmKey = null;
            string? leftCharId = null;
            string? rightCharId = null;
            string activeSpeakerSide = "left";

            int lineIndex = 0;
            string? pendingIllustration = null;
            int currentDecisionGroup = 0;
            string? currentPredicateRefs = null;
            List<string> currentDecisionValues = [];

            foreach (var rawLine in lines)
            {
                var trimmed = rawLine.Trim();
                if (string.IsNullOrWhiteSpace(trimmed)) continue;

                // Ignore internal engine header tags and metadata (e.g. [HEADER(...) ] 初始引导)
                if (trimmed.StartsWith("[HEADER", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                // Check for inline Image illustration command (e.g. [Image(image="avg_0_1")])
                if (trimmed.StartsWith("[Image", StringComparison.OrdinalIgnoreCase))
                {
                    var imgMatch = ImageTagRegex.Match(trimmed);
                    if (imgMatch.Success)
                    {
                        string imgName = imgMatch.Groups[1].Value;
                        if (!string.IsNullOrEmpty(imgName))
                        {
                            pendingIllustration = ResolveImageUrl(imgName);
                        }
                        continue;
                    }
                }

                // Check for Decision command (Doctor interactive choices)
                if (trimmed.StartsWith("[Decision", StringComparison.OrdinalIgnoreCase))
                {
                    var decMatch = DecisionOptionsRegex.Match(trimmed);
                    if (decMatch.Success)
                    {
                        var rawOpts = decMatch.Groups[1].Value;
                        var opts = rawOpts.Split(';').Select(o => o.Trim()).Where(o => !string.IsNullOrEmpty(o)).ToList();
                        if (opts.Count > 0)
                        {
                            currentDecisionGroup++;
                            currentPredicateRefs = null;

                            var valMatch = DecisionValuesRegex.Match(trimmed);
                            currentDecisionValues = valMatch.Success
                                ? valMatch.Groups[1].Value.Split(';').Select(v => v.Trim()).ToList()
                                : Enumerable.Range(1, opts.Count).Select(i => i.ToString()).ToList();

                            lineIndex++;
                            bool isDecisionSceneChange = !string.IsNullOrEmpty(currentBg) && currentBg != previousEmittedBg;
                            if (isDecisionSceneChange) previousEmittedBg = currentBg;

                            bundle.Lines.Add(new StoryDialogueLine
                            {
                                Index = lineIndex,
                                SpeakerName = "Doctor",
                                SpeakerAvatarUrl = $"{AVATAR_CDN_BASE}/npc_001_doctor.png",
                                DialogueText = string.Join(" / ", opts),
                                IsDecision = true,
                                DecisionOptions = opts,
                                DecisionValues = currentDecisionValues,
                                DecisionIndex = currentDecisionGroup,
                                PredicateReferences = null,
                                IllustrationUrl = pendingIllustration,
                                BackgroundCgUrl = ResolveBgUrl(currentBg),
                                IsSceneChange = isDecisionSceneChange,
                                BgmTrackKey = currentBgmKey,
                                BgmTrackTitle = ResolveBgmTitle(currentBgmKey),
                                BgmAudioUrl = ResolveBgmUrl(currentBgmKey)
                            });
                            pendingIllustration = null;
                            continue;
                        }
                    }
                }

                // Check for Predicate branching command (e.g. [Predicate(references="1")] or [Predicate()])
                if (trimmed.StartsWith("[Predicate", StringComparison.OrdinalIgnoreCase))
                {
                    var predMatch = PredicateRefsRegex.Match(trimmed);
                    if (predMatch.Success)
                    {
                        var rawPred = predMatch.Groups[1].Value.Trim();
                        if (string.IsNullOrEmpty(rawPred))
                        {
                            currentPredicateRefs = null;
                        }
                        else
                        {
                            var tokens = rawPred.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Trim()).ToList();
                            if (currentDecisionValues.Count <= 1 || (currentDecisionValues.Count > 0 && currentDecisionValues.All(v => tokens.Contains(v))))
                            {
                                currentPredicateRefs = null;
                            }
                            else
                            {
                                currentPredicateRefs = rawPred;
                            }
                        }
                    }
                    else
                    {
                        currentPredicateRefs = null;
                    }
                    continue;
                }
                else if (trimmed.StartsWith("[Dialog", StringComparison.OrdinalIgnoreCase))
                {
                    currentPredicateRefs = null;
                }

                // Check for StopMusic command (silence scene)
                if (trimmed.StartsWith("[StopMusic", StringComparison.OrdinalIgnoreCase))
                {
                    currentBgmKey = null;
                }

                // Check for BGM command
                if (trimmed.Contains("PlayMusic", StringComparison.OrdinalIgnoreCase))
                {
                    var musicMatch = MusicRegex.Match(trimmed);
                    if (!musicMatch.Success)
                    {
                        musicMatch = MusicIntroRegex.Match(trimmed);
                    }
                    if (musicMatch.Success)
                    {
                        currentBgmKey = musicMatch.Groups[1].Value;
                        if (string.IsNullOrEmpty(bundle.InitialBgmUrl))
                        {
                            bundle.InitialBgmUrl = ResolveBgmUrl(currentBgmKey);
                            bundle.InitialBgmTitle = ResolveBgmTitle(currentBgmKey);
                        }
                    }
                }

                // Check for Background command
                if (trimmed.Contains("Background", StringComparison.OrdinalIgnoreCase))
                {
                    var bgMatch = BgRegex.Match(trimmed);
                    if (bgMatch.Success)
                    {
                        currentBg = bgMatch.Groups[1].Value;
                        if (string.IsNullOrEmpty(bundle.InitialBackgroundUrl))
                        {
                            bundle.InitialBackgroundUrl = ResolveBgUrl(currentBg);
                        }
                    }
                }

                // Check for Character appearance or clearance command (supports both [Character] and [charslot])
                if ((CharClearRegex.IsMatch(trimmed) && !trimmed.Contains("name=", StringComparison.OrdinalIgnoreCase)) ||
                    (CharslotClearRegex.IsMatch(trimmed) && !trimmed.Contains("name=", StringComparison.OrdinalIgnoreCase)))
                {
                    leftCharId = null;
                    rightCharId = null;
                    activeSpeakerSide = "none";
                }
                else if (trimmed.StartsWith("[Character", StringComparison.OrdinalIgnoreCase) ||
                         trimmed.StartsWith("[charslot", StringComparison.OrdinalIgnoreCase))
                {
                    var m1 = CharSlotName1Regex.Match(trimmed);
                    var m2 = CharSlotName2Regex.Match(trimmed);
                    var mf = CharSlotFocusRegex.Match(trimmed);

                    if (m1.Success)
                    {
                        leftCharId = CleanCharacterId(m1.Groups[1].Value);
                    }
                    if (m2.Success)
                    {
                        rightCharId = CleanCharacterId(m2.Groups[1].Value);
                    }
                    else if (!trimmed.Contains("name2=", StringComparison.OrdinalIgnoreCase) && m1.Success)
                    {
                        rightCharId = null;
                    }

                    if (mf.Success && int.TryParse(mf.Groups[1].Value, out int focusVal))
                    {
                        if (focusVal == 1) activeSpeakerSide = "left";
                        else if (focusVal == 2) activeSpeakerSide = "right";
                        else if (focusVal == -1) activeSpeakerSide = "none";
                    }
                    else
                    {
                        activeSpeakerSide = !string.IsNullOrEmpty(leftCharId) ? "left" : "none";
                    }
                }

                // Check for visual effects
                var effect = StoryVisualEffect.None;
                if (trimmed.Contains("CameraShake", StringComparison.OrdinalIgnoreCase) && ShakeRegex.IsMatch(trimmed))
                {
                    effect = StoryVisualEffect.CameraShake;
                }
                else if ((trimmed.Contains("Blocker", StringComparison.OrdinalIgnoreCase) || trimmed.Contains("Fade", StringComparison.OrdinalIgnoreCase)) && FadeRegex.IsMatch(trimmed))
                {
                    effect = StoryVisualEffect.ScreenFlashWhite;
                }

                // Check for dialogue speaker name tag
                if (trimmed.Contains("[name=", StringComparison.OrdinalIgnoreCase))
                {
                    var nameMatch = NameRegex.Match(trimmed);
                    if (nameMatch.Success)
                    {
                        currentSpeaker = nameMatch.Groups[1].Value.Trim();
                        if (string.IsNullOrEmpty(currentSpeaker))
                        {
                            currentSpeaker = null;
                        }
                        else if (!string.IsNullOrEmpty(rightCharId) &&
                                 (currentSpeaker.Contains(rightCharId, StringComparison.OrdinalIgnoreCase) ||
                                  (currentSpeaker.Length >= 4 && rightCharId.Contains(currentSpeaker[..4], StringComparison.OrdinalIgnoreCase))))
                        {
                            activeSpeakerSide = "right";
                        }
                        else if (!string.IsNullOrEmpty(leftCharId) &&
                                 (currentSpeaker.Contains(leftCharId, StringComparison.OrdinalIgnoreCase) ||
                                  (currentSpeaker.Length >= 4 && leftCharId.Contains(currentSpeaker[..4], StringComparison.OrdinalIgnoreCase))))
                        {
                            activeSpeakerSide = "left";
                        }
                    }
                }

                // Extract spoken text (remove bracket tags)
                string spokenText = trimmed.Contains('[') ? BracketTagStripRegex.Replace(trimmed, "").Trim() : trimmed;

                if (!string.IsNullOrWhiteSpace(spokenText))
                {
                    bool isStageDir = (spokenText.StartsWith("<") && spokenText.EndsWith(">")) ||
                                      spokenText.StartsWith("An EKG", StringComparison.OrdinalIgnoreCase) ||
                                      spokenText.StartsWith("The EKG", StringComparison.OrdinalIgnoreCase) ||
                                      spokenText.StartsWith("The sound of", StringComparison.OrdinalIgnoreCase);

                    spokenText = spokenText.Replace("{@nickname}", "Doctor");

                    lineIndex++;
                    bool isSceneChange = !string.IsNullOrEmpty(currentBg) && currentBg != previousEmittedBg;
                    if (isSceneChange) previousEmittedBg = currentBg;

                    var dialogueLine = new StoryDialogueLine
                    {
                        Index = lineIndex,
                        SpeakerName = isStageDir ? null : currentSpeaker,
                        DialogueText = spokenText,
                        IsStageDirection = isStageDir,
                        IllustrationUrl = pendingIllustration,
                        LeftCharacterId = leftCharId,
                        LeftCharacterAvatarUrl = !string.IsNullOrEmpty(leftCharId) ? $"{AVATAR_CDN_BASE}/{leftCharId}.png" : null,
                        LeftCharacterSpriteUrl = !string.IsNullOrEmpty(leftCharId) ? $"{CHAR_SPLASH_BASE}/{leftCharId}_1.png" : null,
                        RightCharacterId = rightCharId,
                        RightCharacterAvatarUrl = !string.IsNullOrEmpty(rightCharId) ? $"{AVATAR_CDN_BASE}/{rightCharId}.png" : null,
                        RightCharacterSpriteUrl = !string.IsNullOrEmpty(rightCharId) ? $"{CHAR_SPLASH_BASE}/{rightCharId}_1.png" : null,
                        ActiveSpeakerSide = activeSpeakerSide,
                        BackgroundCgUrl = ResolveBgUrl(currentBg),
                        IsSceneChange = isSceneChange,
                        BgmTrackKey = currentBgmKey,
                        BgmTrackTitle = ResolveBgmTitle(currentBgmKey),
                        BgmAudioUrl = ResolveBgmUrl(currentBgmKey),
                        Effect = effect,
                        DecisionIndex = currentDecisionGroup,
                        DecisionValues = currentDecisionValues,
                        PredicateReferences = currentPredicateRefs
                    };

                    bundle.Lines.Add(dialogueLine);
                    pendingIllustration = null;
                }
            }

            return bundle;
        }

        private static string CleanCharacterId(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            string normalized = raw;
            if (normalized.StartsWith("avg_", StringComparison.OrdinalIgnoreCase))
            {
                normalized = "char_" + normalized[4..];
            }
            var match = CharIdCleanRegex.Match(normalized);
            if (match.Success)
            {
                string id = match.Groups[1].Value;
                if (id.EndsWith("_ex", StringComparison.OrdinalIgnoreCase))
                {
                    id = id[..^3];
                }
                return id;
            }
            return normalized.Split('#')[0].Split('$')[0].Trim();
        }

        private static readonly HashSet<string> IgnoredSpeakerNames = new(StringComparer.OrdinalIgnoreCase)
        {
            "???", "??", "?", "Distant Voice", "Voice", "Voices", "Unfamiliar Voice", 
            "Familiar Voice", "Mysterious Voice", "Unknown Voice", "Strange Voice",
            "Radio", "Intercom", "Broadcast", "Announcement", "System", "Computer",
            "Someone", "Everyone", "Nobody", "Unknown", "Whisper", "Echo", "Shadow"
        };

        public static bool IsValidCharacterName(string? name)
        {
            if (string.IsNullOrWhiteSpace(name)) return false;
            var trimmed = name.Trim();
            if (trimmed.Contains('?') || trimmed.Contains('？')) return false;
            if (IgnoredSpeakerNames.Contains(trimmed)) return false;
            if (trimmed.EndsWith("Voice", StringComparison.OrdinalIgnoreCase)) return false;
            if (trimmed.StartsWith("Distant", StringComparison.OrdinalIgnoreCase)) return false;
            return true;
        }

        #endregion

        #region Phase 3: Media & CDN Resolution Helpers

        private sealed class BgmCacheDto
        {
            public string Key { get; set; } = string.Empty;
            public string Url { get; set; } = string.Empty;
            public string Title { get; set; } = string.Empty;
        }

        private static void RegisterBgmStem(string stem, string url, string title)
        {
            RegisterStemInDictionary(BgmTracks, stem, url, title);
        }

        private static void RegisterStemInDictionary(System.Collections.Concurrent.ConcurrentDictionary<string, (string Url, string Title)> dict, string stem, string url, string title)
        {
            if (string.IsNullOrWhiteSpace(stem) || string.IsNullOrWhiteSpace(url)) return;
            string cleanStem = stem.Trim().TrimStart('$');

            dict[cleanStem] = (url, title);
            dict[$"${cleanStem}"] = (url, title);
            dict[$"{cleanStem}_loop"] = (url, title);
            dict[$"${cleanStem}_loop"] = (url, title);
            dict[$"{cleanStem}_intro"] = (url, title);
            dict[$"${cleanStem}_intro"] = (url, title);

            string[] prefixes = ["m_dia_", "m_avg_", "m_bat_", "m_sys_"];
            foreach (var p in prefixes)
            {
                if (cleanStem.StartsWith(p, StringComparison.OrdinalIgnoreCase))
                {
                    string shortKey = cleanStem[p.Length..];
                    if (!string.IsNullOrWhiteSpace(shortKey))
                    {
                        dict.TryAdd(shortKey, (url, title));
                        dict.TryAdd($"${shortKey}", (url, title));
                        dict.TryAdd($"{shortKey}_loop", (url, title));
                        dict.TryAdd($"${shortKey}_loop", (url, title));
                        dict.TryAdd($"{shortKey}_intro", (url, title));
                        dict.TryAdd($"${shortKey}_intro", (url, title));
                    }
                    break;
                }
            }
        }

        private static string? ConvertSoundBetaPathToCdnUrl(string? rawAudioPath, string? fallbackSource = null)
        {
            if (!string.IsNullOrWhiteSpace(rawAudioPath))
            {
                string rel = rawAudioPath.Trim().TrimStart('/');
                if (!rel.StartsWith("audio/", StringComparison.OrdinalIgnoreCase))
                {
                    rel = "audio/" + rel;
                }
                return $"{AUDIO_CDN_BASE}/{rel}";
            }

            if (!string.IsNullOrWhiteSpace(fallbackSource) &&
                (fallbackSource.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase) ||
                 fallbackSource.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase) ||
                 fallbackSource.Contains(".ogg?", StringComparison.OrdinalIgnoreCase)))
            {
                return fallbackSource;
            }

            return null;
        }

        /// <summary>
        /// Dynamically loads the 400+ Arknights story BGM catalog from music.json &amp; ost.json
        /// with 7-day L2 disk caching for instant startup.
        /// </summary>
        public async Task EnsureBgmCatalogLoadedAsync()
        {
            if (_bgmCatalogInitialized) return;

            await _bgmCatalogLock.WaitAsync();
            try
            {
                if (_bgmCatalogInitialized) return;

                // Clean up any legacy v1 cache that contained invalid GitHub raw wav urls
                string legacyCacheFile = Path.Combine(StoryCacheDir, "bgm_catalog_cache.json");
                if (File.Exists(legacyCacheFile))
                {
                    try { File.Delete(legacyCacheFile); } catch { }
                }

                string bgmCacheFile = Path.Combine(StoryCacheDir, "bgm_catalog_v2.json");
                if (File.Exists(bgmCacheFile) && File.GetLastWriteTimeUtc(bgmCacheFile) > DateTime.UtcNow.AddDays(-7))
                {
                    try
                    {
                        var diskJson = await File.ReadAllTextAsync(bgmCacheFile, System.Text.Encoding.UTF8);
                        var cachedList = JsonSerializer.Deserialize<List<BgmCacheDto>>(diskJson);
                        if (cachedList != null && cachedList.Count > 50 && !cachedList[0].Url.Contains("raw.githubusercontent.com"))
                        {
                            foreach (var item in cachedList)
                            {
                                RegisterBgmStem(item.Key, item.Url, item.Title);
                            }
                            _bgmCatalogInitialized = true;
                            _logger.LogInformation("[Story BGM Engine] Loaded {Count} BGM tracks from local disk cache.", cachedList.Count);
                            return;
                        }
                    }
                    catch { }
                }

                var musicTask = FetchTextWithTimeoutAsync("https://arknights.timo.beer/json/music.json?v=e10aa4a37522", 5000);
                var ostTask = FetchTextWithTimeoutAsync("https://arknights.timo.beer/json/ost.json?v=60e98290b686", 5000);
                await Task.WhenAll(musicTask, ostTask);

                var savedEntries = new List<BgmCacheDto>();
                string? musicJson = await musicTask;
                if (!string.IsNullOrWhiteSpace(musicJson))
                {
                    try
                    {
                        using var doc = JsonDocument.Parse(musicJson);
                        if (doc.RootElement.TryGetProperty("tracks", out var tracksObj) && tracksObj.ValueKind == JsonValueKind.Object)
                        {
                            foreach (var prop in tracksObj.EnumerateObject())
                            {
                                string stem = prop.Name;
                                var val = prop.Value;
                                string loop = val.TryGetProperty("loop", out var lp) ? lp.GetString() ?? "" : "";
                                string intro = val.TryGetProperty("intro", out var it) ? it.GetString() ?? "" : "";
                                string label = val.TryGetProperty("label", out var lb) ? lb.GetString() ?? "" : "";
                                string name = val.TryGetProperty("name", out var nm) ? nm.GetString() ?? "" : "";

                                string? url = ConvertSoundBetaPathToCdnUrl(!string.IsNullOrWhiteSpace(loop) ? loop : intro);
                                if (!string.IsNullOrWhiteSpace(url))
                                {
                                    string title = !string.IsNullOrWhiteSpace(name) && !string.IsNullOrWhiteSpace(label)
                                        ? $"{name} — {label}"
                                        : (!string.IsNullOrWhiteSpace(name) ? name : (!string.IsNullOrWhiteSpace(label) ? $"BGM: {label}" : $"BGM: {stem}"));

                                    RegisterBgmStem(stem, url, title);
                                    savedEntries.Add(new BgmCacheDto { Key = stem, Url = url, Title = title });
                                }
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogDebug(ex, "[Story BGM Engine] Error parsing music.json.");
                    }
                }

                string? ostJson = await ostTask;
                if (!string.IsNullOrWhiteSpace(ostJson))
                {
                    try
                    {
                        using var doc = JsonDocument.Parse(ostJson);
                        if (doc.RootElement.TryGetProperty("tracks", out var tracksObj) && tracksObj.ValueKind == JsonValueKind.Object)
                        {
                            foreach (var prop in tracksObj.EnumerateObject())
                            {
                                string eventKey = prop.Name;
                                var val = prop.Value;
                                string stem = val.TryGetProperty("stem", out var st) ? st.GetString() ?? eventKey : eventKey;
                                string loop = val.TryGetProperty("loop", out var lp) ? lp.GetString() ?? "" : "";
                                string intro = val.TryGetProperty("intro", out var it) ? it.GetString() ?? "" : "";
                                string source = val.TryGetProperty("source", out var sr) ? sr.GetString() ?? "" : "";
                                string title = val.TryGetProperty("title", out var tt) ? tt.GetString() ?? eventKey : eventKey;

                                string? url = ConvertSoundBetaPathToCdnUrl(!string.IsNullOrWhiteSpace(loop) ? loop : intro, source);
                                if (!string.IsNullOrWhiteSpace(url))
                                {
                                    RegisterBgmStem(stem, url, title);
                                    BgmTracks[eventKey] = (url, title);
                                    savedEntries.Add(new BgmCacheDto { Key = stem, Url = url, Title = title });
                                }
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogDebug(ex, "[Story BGM Engine] Error parsing ost.json.");
                    }
                }

                if (savedEntries.Count > 0)
                {
                    try
                    {
                        if (!Directory.Exists(StoryCacheDir))
                        {
                            Directory.CreateDirectory(StoryCacheDir);
                        }
                        var jsonOut = JsonSerializer.Serialize(savedEntries);
                        await File.WriteAllTextAsync(bgmCacheFile, jsonOut, System.Text.Encoding.UTF8);
                        _logger.LogInformation("[Story BGM Engine] Cached {Count} canonical BGM tracks to disk.", savedEntries.Count);
                    }
                    catch { }
                }

                _bgmCatalogInitialized = true;
            }
            finally
            {
                _bgmCatalogLock.Release();
            }
        }

        private static (string Url, string Title)? TryLookupBgm(string? bgmKey)
        {
            if (string.IsNullOrWhiteSpace(bgmKey)) return null;

            string raw = bgmKey.Trim();
            if (BgmTracks.TryGetValue(raw, out var direct)) return direct;

            string clean = raw.TrimStart('$');
            if (BgmTracks.TryGetValue(clean, out var cleanHit)) return cleanHit;

            string core = clean;
            if (core.EndsWith("_loop", StringComparison.OrdinalIgnoreCase))
                core = core[..^5];
            else if (core.EndsWith("_intro", StringComparison.OrdinalIgnoreCase))
                core = core[..^6];

            if (BgmTracks.TryGetValue(core, out var coreHit)) return coreHit;

            string[] prefixes = ["m_avg_", "m_dia_", "m_bat_", "m_sys_"];
            foreach (var p in prefixes)
            {
                if (BgmTracks.TryGetValue(p + core, out var prefHit)) return prefHit;
            }

            // If the stem is an official Arknights sound pattern (e.g. starts with m_), try dynamic CDN fallback
            if (clean.StartsWith("m_", StringComparison.OrdinalIgnoreCase))
            {
                string url = $"{AUDIO_CDN_BASE}/audio/sound_beta_2/music/avg/{clean}_loop.mp3";
                return (url, $"BGM: {clean}");
            }

            // Fixed canonical baseline fallback
            if (BgmTracks.TryGetValue("m_avg_normal", out var def))
            {
                return def;
            }

            return ($"{AUDIO_CDN_BASE}/audio/sound_beta_2/music/avg/m_avg_normal_loop.mp3", "Rhodes Island (Normal)");
        }

        public string? ResolveBgmUrl(string? bgmKey)
        {
            if (string.IsNullOrWhiteSpace(bgmKey))
            {
                return null;
            }
            return TryLookupBgm(bgmKey)?.Url;
        }

        public string ResolveBgmTitle(string? bgmKey)
        {
            if (string.IsNullOrWhiteSpace(bgmKey))
            {
                return "Silence (Immersive Ambience)";
            }

            string raw = bgmKey.Trim();
            if (BgmTracks.TryGetValue(raw, out var direct)) return direct.Title;

            string clean = raw.TrimStart('$');
            if (BgmTracks.TryGetValue(clean, out var cleanHit)) return cleanHit.Title;

            string core = clean;
            if (core.EndsWith("_loop", StringComparison.OrdinalIgnoreCase)) core = core[..^5];
            else if (core.EndsWith("_intro", StringComparison.OrdinalIgnoreCase)) core = core[..^6];

            if (BgmTracks.TryGetValue(core, out var coreHit)) return coreHit.Title;
            foreach (var p in new[] { "m_avg_", "m_dia_", "m_bat_", "m_sys_" })
            {
                if (BgmTracks.TryGetValue(p + core, out var prefHit)) return prefHit.Title;
            }

            return $"OST: {core}";
        }

        public string ResolveBgUrl(string? bgName)
        {
            if (string.IsNullOrEmpty(bgName))
            {
                return $"{AVG_BG_CDN_BASE}/bg_black.png";
            }

            string clean = Path.GetFileNameWithoutExtension(bgName.Trim()).ToLowerInvariant();
            if (clean.StartsWith("avg_") || clean.StartsWith("bg_0_"))
            {
                return $"https://cdn.jsdelivr.net/gh/Aceship/Arknight-Images@main/avg/images/{clean}.png";
            }
            return $"{AVG_BG_CDN_BASE}/{clean}.png";
        }

        public static string? ResolveImageUrl(string? imgName)
        {
            if (string.IsNullOrWhiteSpace(imgName)) return null;
            string clean = Path.GetFileNameWithoutExtension(imgName.Trim()).ToLowerInvariant();
            return $"https://cdn.jsdelivr.net/gh/Aceship/Arknight-Images@main/avg/images/{clean}.png";
        }

        public string? GetYouTubePvUrl(string? storyId)
        {
            if (string.IsNullOrEmpty(storyId)) return null;

            if (EventYouTubePvMap.TryGetValue(storyId, out var videoId))
            {
                return $"https://www.youtube.com/embed/{videoId}?autoplay=1&rel=0&enablejsapi=1";
            }

            if (storyId.Length == 11 && !storyId.Contains('/'))
            {
                return $"https://www.youtube.com/embed/{storyId}?autoplay=1&rel=0&enablejsapi=1";
            }

            return null;
        }

        private static readonly string StoryCacheDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Cache", "Stories");
        private static readonly string StorySummaryCacheDir = Path.Combine(StoryCacheDir, "Summaries");
        private static readonly Regex OperatorRecordIdRegex = new(@"char_\d+_([a-zA-Z0-9]+)", RegexOptions.Compiled);

        private async Task<string?> FetchTextWithTimeoutAsync(string url, int timeoutMs = 4000)
        {
            try
            {
                using var cts = new CancellationTokenSource(timeoutMs);
                var response = await _httpClient.GetAsync(url, cts.Token);
                if (response.IsSuccessStatusCode)
                {
                    var text = await response.Content.ReadAsStringAsync(cts.Token);
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        return text;
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "[Story HTTP] Fetch failed or timed out ({Timeout}ms): {Url}", timeoutMs, url);
            }
            return null;
        }

        private async Task<string> TryFetchScriptTextAsync(string storyPath)
        {
            string cleanPath = storyPath.TrimStart('/').Replace(".txt", "").Replace(".json", "");
            string localCacheFile = Path.Combine(StoryCacheDir, cleanPath.Replace('/', '_') + ".txt");

            // 1. Check local disk cache for instant offline access
            try
            {
                if (File.Exists(localCacheFile))
                {
                    string localContent = await File.ReadAllTextAsync(localCacheFile, System.Text.Encoding.UTF8);
                    if (!string.IsNullOrWhiteSpace(localContent))
                    {
                        _logger.LogInformation("[Story Cache Hit] Loaded offline script from disk: {Path}", localCacheFile);
                        return localContent;
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "[Story Cache] Error reading local script cache.");
            }

            var candidatePaths = new List<string>();
            if (cleanPath.EndsWith("_beg", StringComparison.OrdinalIgnoreCase) || cleanPath.EndsWith("_end", StringComparison.OrdinalIgnoreCase))
            {
                candidatePaths.Add(cleanPath);
            }
            else
            {
                candidatePaths.Add(cleanPath);
                candidatePaths.Add($"{cleanPath}_beg");
                candidatePaths.Add($"{cleanPath}_end");
            }

            // Automatic expansion for Operator Records (Memory):
            // e.g. "obt/record/record_char_4100_caper_1" or "obt/memory/story_caper_1_1"
            var charMatch = OperatorRecordIdRegex.Match(cleanPath);
            if (charMatch.Success)
            {
                string shortId = charMatch.Groups[1].Value.ToLowerInvariant();
                candidatePaths.Add($"obt/memory/story_{shortId}_1_1");
                candidatePaths.Add($"obt/memory/story_{shortId}_1_2");
                candidatePaths.Add($"obt/memory/story_{shortId}_2_1");
            }
            else if (cleanPath.Contains("memory", StringComparison.OrdinalIgnoreCase))
            {
                string shortId = cleanPath.Split('_')[^1].ToLowerInvariant();
                var memCandidate = $"obt/memory/story_{shortId}_1_1";
                if (!candidatePaths.Contains(memCandidate))
                {
                    candidatePaths.Add(memCandidate);
                }
            }

            // Query candidate paths in parallel per CDN tier (jsDelivr first with 4s timeout)
            foreach (var baseUrl in ScriptBaseUrls)
            {
                var tasks = candidatePaths
                    .Select(c => FetchTextWithTimeoutAsync($"{baseUrl}/{c}.txt", 4000))
                    .ToArray();

                var results = await Task.WhenAll(tasks);
                string? matchedText = results.FirstOrDefault(r => !string.IsNullOrWhiteSpace(r));

                if (!string.IsNullOrWhiteSpace(matchedText))
                {
                    _logger.LogInformation("[Story Parser] Successfully fetched script ({Bytes} bytes) from CDN tier: {BaseUrl}", matchedText.Length, baseUrl);

                    // Save to local disk cache for offline access
                    try
                    {
                        if (!Directory.Exists(StoryCacheDir))
                        {
                            Directory.CreateDirectory(StoryCacheDir);
                        }
                        await File.WriteAllTextAsync(localCacheFile, matchedText, System.Text.Encoding.UTF8);
                    }
                    catch (Exception cEx)
                    {
                        _logger.LogDebug(cEx, "[Story Cache] Failed to write offline cache file.");
                    }

                    return matchedText;
                }
            }

            _logger.LogWarning("[Story Parser Warning] All remote script attempts exhausted for '{Path}'.", storyPath);
            return string.Empty;
        }

        /// <summary>
        /// Clears all offline cached story scripts, summaries, and in-memory story caches.
        /// </summary>
        public Task ClearStoryOfflineCacheAsync()
        {
            try
            {
                _bundleCache.Clear();
                _summaryCache.Clear();
                _cachedSpecialOps = null;
                _cachedPublicAffairs = null;
                _cachedMainChapterEpisodes.Clear();

                if (Directory.Exists(StoryCacheDir))
                {
                    Directory.Delete(StoryCacheDir, true);
                    Directory.CreateDirectory(StoryCacheDir);
                    _logger.LogInformation("[Story Cache] Successfully purged all offline story files and RAM caches.");
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "[Story Cache] Error clearing story cache.");
            }
            return Task.CompletedTask;
        }

        /// <summary>
        /// Returns total size of cached story scripts on disk in bytes.
        /// </summary>
        public long GetStoryCacheSizeBytes()
        {
            try
            {
                if (!Directory.Exists(StoryCacheDir)) return 0;
                var dirInfo = new DirectoryInfo(StoryCacheDir);
                return dirInfo.EnumerateFiles("*.*", SearchOption.AllDirectories).Sum(f => f.Length);
            }
            catch
            {
                return 0;
            }
        }

        /// <summary>
        /// Returns total number of cached story script files on disk.
        /// </summary>
        public int GetStoryCacheFileCount()
        {
            try
            {
                if (!Directory.Exists(StoryCacheDir)) return 0;
                var dirInfo = new DirectoryInfo(StoryCacheDir);
                return dirInfo.EnumerateFiles("*.txt", SearchOption.TopDirectoryOnly).Count();
            }
            catch
            {
                return 0;
            }
        }

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> _summaryCache = new(StringComparer.OrdinalIgnoreCase);
        private const string EmptySummarySentinel = "__NONE__";

        /// <summary>
        /// Fetches the official in-game synopsis/skip summary text for a story chapter from [uc]info archives.
        /// Uses L1 RAM cache, L2 Disk cache (including negative cache), and parallel fast CDN requests.
        /// </summary>
        public async Task<string> GetStorySummaryAsync(string? storyPath)
        {
            if (string.IsNullOrWhiteSpace(storyPath))
                return string.Empty;

            string cleanPath = storyPath.TrimStart('/').Replace(".txt", "").Replace(".json", "");
            if (_summaryCache.TryGetValue(cleanPath, out var cachedSummary))
            {
                return cachedSummary;
            }

            string summaryCacheFile = Path.Combine(StorySummaryCacheDir, cleanPath.Replace('/', '_') + ".summary.txt");
            try
            {
                if (File.Exists(summaryCacheFile))
                {
                    var diskVal = (await File.ReadAllTextAsync(summaryCacheFile, System.Text.Encoding.UTF8)).Trim();
                    string resolved = diskVal == EmptySummarySentinel ? string.Empty : diskVal;
                    _summaryCache[cleanPath] = resolved;
                    return resolved;
                }
            }
            catch { }

            string normPath = cleanPath;
            if (normPath.StartsWith("[uc]info/", StringComparison.OrdinalIgnoreCase))
                normPath = normPath.Substring(9);
            else if (normPath.StartsWith("info/", StringComparison.OrdinalIgnoreCase))
                normPath = normPath.Substring(5);

            var pathsToTry = new List<string> { normPath };
            if (normPath.EndsWith("_beg", StringComparison.OrdinalIgnoreCase) || normPath.EndsWith("_end", StringComparison.OrdinalIgnoreCase))
            {
                pathsToTry.Add(normPath[..^4]);
            }
            else
            {
                pathsToTry.Add($"{normPath}_beg");
                pathsToTry.Add($"{normPath}_end");
            }

            // Prioritize fast jsDelivr CDN first, then raw GitHub fallback
            foreach (var baseUrl in ScriptBaseUrls)
            {
                var tasks = pathsToTry
                    .Select(p => FetchTextWithTimeoutAsync($"{baseUrl}/[uc]info/{p}.txt", 3500))
                    .ToArray();

                var results = await Task.WhenAll(tasks);
                var found = results.FirstOrDefault(r => !string.IsNullOrWhiteSpace(r));
                if (!string.IsNullOrWhiteSpace(found))
                {
                    string summary = found.Trim();
                    _summaryCache[cleanPath] = summary;
                    try
                    {
                        if (!Directory.Exists(StorySummaryCacheDir))
                        {
                            Directory.CreateDirectory(StorySummaryCacheDir);
                        }
                        await File.WriteAllTextAsync(summaryCacheFile, summary, System.Text.Encoding.UTF8);
                    }
                    catch { }
                    return summary;
                }
            }

            // Negative cache: record empty summary so we never re-request 404s for this episode
            _summaryCache[cleanPath] = string.Empty;
            try
            {
                if (!Directory.Exists(StorySummaryCacheDir))
                {
                    Directory.CreateDirectory(StorySummaryCacheDir);
                }
                await File.WriteAllTextAsync(summaryCacheFile, EmptySummarySentinel, System.Text.Encoding.UTF8);
            }
            catch { }

            return string.Empty;
        }

        private async Task<string> TryFetchInfoTextAsync(string storyPath)
        {
            return await GetStorySummaryAsync(storyPath);
        }

        #endregion

        #region Phase 4: Curated Act & Comprehensive Chapter Catalog

        private static List<StoryEpisodeInfo> BuildChapter0Episodes()
        {
            var list = new List<StoryEpisodeInfo>
            {
                new StoryEpisodeInfo
                {
                    StoryId = "0_0",
                    StoryCode = "0-0",
                    StoryName = "Awakening",
                    StoryPath = "obt/guide/beg/0_welcome_to_guide"
                }
            };
            list.AddRange(GenerateChapterEpisodes(0, 1, 11));
            return list;
        }

        private StoryActGroup BuildAct1Group()
        {
            return new StoryActGroup
            {
                ActId = "act_1",
                ActTitle = "Act 1: Hour of an Awakening",
                ActDescription = "Chapters 0 - 3: The Doctor awakens amidst the ruins of Chernobog. Rhodes Island breaks through the Reunion siege.",
                MainNodes =
                [
                    new StoryNode
                    {
                        Id = "main_ch0",
                        Code = "Chapter 0",
                        Title = "Prologue: Evil Time Part 1",
                        SubTitle = "Chernobog Sarkaz Awakening",
                        Description = "The rescue operation to retrieve the Doctor from the research facility sarcophagus in Chernobog.",
                        NodeType = StoryNodeType.MainTheme,
                        ChapterId = "ch_0",
                        ActNumber = "1",
                        BannerUrl = $"{AVG_IMAGE_CDN_BASE}/avg_ep00.png",
                        Episodes = GetMainChapterEpisodes("main_0", BuildChapter0Episodes)
                    },
                    new StoryNode
                    {
                        Id = "main_ch1",
                        Code = "Chapter 1",
                        Title = "Evil Time Part 2",
                        SubTitle = "Escape from Chernobog",
                        Description = "A desperate escape under the onslaught of the Catastrophe and the Reunion movement.",
                        NodeType = StoryNodeType.MainTheme,
                        ChapterId = "ch_1",
                        ActNumber = "1",
                        BannerUrl = $"{AVG_IMAGE_CDN_BASE}/avg_ep01.png",
                        Episodes = GetMainChapterEpisodes("main_1", () => GenerateChapterEpisodes(1, 1, 12))
                    },
                    new StoryNode
                    {
                        Id = "main_ch2",
                        Code = "Chapter 2",
                        Title = "Separate Paths",
                        SubTitle = "Lungmen Underworld Infiltration",
                        Description = "Rhodes Island establishes an alliance with the Lungmen Guard Department (LGD) and Chief Inspector Wei Yenwu.",
                        NodeType = StoryNodeType.MainTheme,
                        ChapterId = "ch_2",
                        ActNumber = "1",
                        BannerUrl = $"{AVG_IMAGE_CDN_BASE}/avg_ep02.png",
                        Episodes = GetMainChapterEpisodes("main_2", () => GenerateChapterEpisodes(2, 1, 10))
                    },
                    new StoryNode
                    {
                        Id = "main_ch3",
                        Code = "Chapter 3",
                        Title = "Stinging Shock",
                        SubTitle = "The Tragedy of Skullshatterer",
                        Description = "The tragedy of Alex (Skullshatterer) and Misha, leading to Amiya's emotional awakening.",
                        NodeType = StoryNodeType.MainTheme,
                        ChapterId = "ch_3",
                        ActNumber = "1",
                        BannerUrl = $"{AVG_IMAGE_CDN_BASE}/avg_ep03.png",
                        Episodes = GetMainChapterEpisodes("main_3", () => GenerateChapterEpisodes(3, 1, 8))
                    }
                ],
                LinkedEvents =
                [
                    new StoryNode
                    {
                        Id = "act13side",
                        Code = "INTERLUDE",
                        Title = "Darknights Memoir",
                        SubTitle = "Babel & The Mercenary's Past",
                        Description = "The past of W, Ines, Hoederer, and the fall of Queen Theresa aboard the landship Babel.",
                        NodeType = StoryNodeType.Intermezzi,
                        BannerUrl = GetEventBannerUrl("act13side"),
                        DefaultBgmKey = "m_bat_act13side_01",
                        YouTubePvId = "s_6iLn-my9I",
                        Episodes =
                        [
                            new StoryEpisodeInfo { StoryId = "dm_1", StoryCode = "DM-1", StoryName = "Nameless Mercenaries", StoryPath = "activities/act13side/level_act13side_01" },
                            new StoryEpisodeInfo { StoryId = "dm_2", StoryCode = "DM-2", StoryName = "The Sarkaz March", StoryPath = "activities/act13side/level_act13side_02" },
                            new StoryEpisodeInfo { StoryId = "dm_4", StoryCode = "DM-4", StoryName = "Blood and Mud", StoryPath = "activities/act13side/level_act13side_04" },
                            new StoryEpisodeInfo { StoryId = "dm_6", StoryCode = "DM-6", StoryName = "Babel's Shadow", StoryPath = "activities/act13side/level_act13side_06" },
                            new StoryEpisodeInfo { StoryId = "dm_8", StoryCode = "DM-8", StoryName = "Before Dawn", StoryPath = "activities/act13side/level_act13side_08" }
                        ],
                        ChildRecords =
                        [
                            new StoryNode { Id = "rec_w", Code = "RECORD", Title = "W: The Smile of Sarkaz", RelatedOperatorId = "char_113_cqbw", NodeType = StoryNodeType.OperatorRecord },
                            new StoryNode { Id = "rec_scout", Code = "RECORD", Title = "Scout: The Silent Pledge", RelatedOperatorId = "char_002_amiya", NodeType = StoryNodeType.OperatorRecord }
                        ]
                    },
                    new StoryNode
                    {
                        Id = "act9d0",
                        Code = "SIDE STORY",
                        Title = "Code of Brawl",
                        SubTitle = "Penguin Logistics Gang War",
                        Description = "A chaotic night between the Lungmen Mafia families and Emperor's Penguin Logistics.",
                        NodeType = StoryNodeType.SideStory,
                        BannerUrl = GetEventBannerUrl("act9d0"),
                        YouTubePvId = "jfBBEoJ_e4A",
                        Episodes =
                        [
                            new StoryEpisodeInfo { StoryId = "cb_1", StoryCode = "CB-1", StoryName = "Midnight Delivery", StoryPath = "activities/act9d0/level_act9d0_01" },
                            new StoryEpisodeInfo { StoryId = "cb_5", StoryCode = "CB-5", StoryName = "Crossfire", StoryPath = "activities/act9d0/level_act9d0_05" },
                            new StoryEpisodeInfo { StoryId = "cb_10", StoryCode = "CB-10", StoryName = "Morning Light", StoryPath = "activities/act9d0/level_act9d0_10" }
                        ],
                        ChildRecords =
                        [
                            new StoryNode { Id = "rec_texas", Code = "RECORD", Title = "Texas: Rain in Lungmen", RelatedOperatorId = "char_102_texas", NodeType = StoryNodeType.OperatorRecord },
                            new StoryNode { Id = "rec_exu", Code = "RECORD", Title = "Exusiai: Apple Pie & Guns", RelatedOperatorId = "char_103_angel", NodeType = StoryNodeType.OperatorRecord }
                        ]
                    }
                ]
            };
        }

        private StoryActGroup BuildAct2Group()
        {
            return new StoryActGroup
            {
                ActId = "act_2",
                ActTitle = "Act 2: Shatter of a Star",
                ActDescription = "Chapters 4 - 8: The Chernobog-Lungmen war. Confrontation with Talulah, FrostNova, Patriot, and the secret of the Deathless Black Snake.",
                MainNodes =
                [
                    new StoryNode
                    {
                        Id = "main_ch4",
                        Code = "Chapter 4",
                        Title = "Burning Run",
                        SubTitle = "The Frozen Battlefield",
                        Description = "Rhodes Island enters the untamed wilderness and clashes with Mephisto and the infected Herd.",
                        NodeType = StoryNodeType.MainTheme,
                        ChapterId = "ch_4",
                        ActNumber = "2",
                        BannerUrl = $"{AVG_IMAGE_CDN_BASE}/avg_ep04.png",
                        Episodes = GetMainChapterEpisodes("main_4", () => GenerateChapterEpisodes(4, 1, 10))
                    },
                    new StoryNode
                    {
                        Id = "main_ch5",
                        Code = "Chapter 5",
                        Title = "Necessary Solutions",
                        SubTitle = "Defense of Lungmen Core",
                        Description = "Wei Yenwu activates the Shadow Guard to eradicate the Reunion threat within Lungmen.",
                        NodeType = StoryNodeType.MainTheme,
                        ChapterId = "ch_5",
                        ActNumber = "2",
                        BannerUrl = $"{AVG_IMAGE_CDN_BASE}/avg_ep05.png",
                        Episodes = GetMainChapterEpisodes("main_5", () => GenerateChapterEpisodes(5, 1, 10))
                    },
                    new StoryNode
                    {
                        Id = "main_ch6",
                        Code = "Chapter 6",
                        Title = "Partial Necrosis",
                        SubTitle = "The Tragedy of FrostNova",
                        Description = "The tragedy of the Ice Princess FrostNova and her final promise to the Doctor amidst the snow.",
                        NodeType = StoryNodeType.MainTheme,
                        ChapterId = "ch_6",
                        ActNumber = "2",
                        BannerUrl = $"{AVG_IMAGE_CDN_BASE}/avg_ep06.png",
                        Episodes = GetMainChapterEpisodes("main_6", () => GenerateChapterEpisodes(6, 1, 16))
                    },
                    new StoryNode
                    {
                        Id = "main_ch7",
                        Code = "Chapter 7",
                        Title = "The Birth of Tragedy",
                        SubTitle = "Patriot's Unbroken Shield",
                        Description = "A fateful clash with Patriot — the last pureblood Wendigo warrior of Terra.",
                        NodeType = StoryNodeType.MainTheme,
                        ChapterId = "ch_7",
                        ActNumber = "2",
                        BannerUrl = $"{AVG_IMAGE_CDN_BASE}/avg_ep07.png",
                        Episodes = GetMainChapterEpisodes("main_7", () => GenerateChapterEpisodes(7, 1, 18))
                    },
                    new StoryNode
                    {
                        Id = "main_ch8",
                        Code = "Chapter 8",
                        Title = "Roaring Flare",
                        SubTitle = "The Fall of the Immortal Black Snake",
                        Description = "The decisive battle atop the Chernobog control tower to liberate Talulah from Koschei's possession.",
                        NodeType = StoryNodeType.MainTheme,
                        ChapterId = "ch_8",
                        ActNumber = "2",
                        BannerUrl = $"{AVG_IMAGE_CDN_BASE}/avg_ep08.png",
                        Episodes = GetMainChapterEpisodes("main_8", () => GenerateChapterEpisodes(8, 1, 16))
                    }
                ],
                LinkedEvents =
                [
                    new StoryNode
                    {
                        Id = "act17side",
                        Code = "SIDE STORY",
                        Title = "Under Tides",
                        SubTitle = "The Abyssal Call",
                        Description = "Gladiia and Specter journey to a remote Iberian coastal town to confront the emerging Seaborn swarm.",
                        NodeType = StoryNodeType.SideStory,
                        BannerUrl = GetEventBannerUrl("act17side"),
                        DefaultBgmKey = "m_bat_act17side_01",
                        YouTubePvId = "U_laI-G21fo",
                        Episodes =
                        [
                            new StoryEpisodeInfo { StoryId = "ut_1", StoryCode = "SV-1", StoryName = "The Mist", StoryPath = "activities/act17side/level_act17side_01" },
                            new StoryEpisodeInfo { StoryId = "ut_5", StoryCode = "SV-5", StoryName = "Church of the Deep", StoryPath = "activities/act17side/level_act17side_05" },
                            new StoryEpisodeInfo { StoryId = "ut_9", StoryCode = "SV-9", StoryName = "Tide's End", StoryPath = "activities/act17side/level_act17side_09" }
                        ],
                        ChildRecords =
                        [
                            new StoryNode { Id = "rec_gladiia", Code = "RECORD", Title = "Gladiia: The Ocean's Call", RelatedOperatorId = "char_472_pasngr", NodeType = StoryNodeType.OperatorRecord },
                            new StoryNode { Id = "rec_specter", Code = "RECORD", Title = "Specter: The Red Stained Nun", RelatedOperatorId = "char_143_ghost", NodeType = StoryNodeType.OperatorRecord }
                        ]
                    },
                    new StoryNode
                    {
                        Id = "act16side",
                        Code = "INTERLUDE",
                        Title = "A Walk in the Dust",
                        SubTitle = "Kal'tsit's Century Long Odyssey",
                        Description = "Kal'tsit's century-long journey across the hostile lands of Sargon and Ursus.",
                        NodeType = StoryNodeType.Intermezzi,
                        BannerUrl = GetEventBannerUrl("act16side"),
                        YouTubePvId = "ptTcDSQF8nw",
                        Episodes =
                        [
                            new StoryEpisodeInfo { StoryId = "wd_1", StoryCode = "WD-1", StoryName = "The Wanderer", StoryPath = "activities/act16side/level_act16side_01" },
                            new StoryEpisodeInfo { StoryId = "wd_8", StoryCode = "WD-8", StoryName = "Dust of Ages", StoryPath = "activities/act16side/level_act16side_08" }
                        ],
                        ChildRecords =
                        [
                            new StoryNode { Id = "rec_kal_dust", Code = "RECORD", Title = "Passenger: The Sandstorm", RelatedOperatorId = "char_472_pasngr", NodeType = StoryNodeType.OperatorRecord }
                        ]
                    },
                    new StoryNode
                    {
                        Id = "act11d0",
                        Code = "STORY COLLECTION",
                        Title = "Children of Ursus",
                        SubTitle = "Nightmare at Peterheim High",
                        Description = "Haunting memories sealed inside Peterheim Middle School among the Ursus student council.",
                        NodeType = StoryNodeType.StoryCollection,
                        BannerUrl = GetEventBannerUrl("act11d0"),
                        YouTubePvId = "jfBBEoJ_e4A",
                        Episodes =
                        [
                            new StoryEpisodeInfo { StoryId = "cu_1", StoryCode = "SV-1", StoryName = "White Flower", StoryPath = "activities/act11d0/level_act11d0_01" }
                        ],
                        ChildRecords =
                        [
                            new StoryNode { Id = "rec_rosa", Code = "RECORD", Title = "Rosa: The Broken Noble", RelatedOperatorId = "char_196_sunbr", NodeType = StoryNodeType.OperatorRecord }
                        ]
                    }
                ]
            };
        }

        private StoryActGroup BuildAct3Group()
        {
            return new StoryActGroup
            {
                ActId = "act_3",
                ActTitle = "Act 3: Shadow of a Rapid Star",
                ActDescription = "Chapters 9 - 14: War erupts in the Victorian Empire. The Sarkaz uprising and Columbia's conquest of the skies.",
                MainNodes =
                [
                    new StoryNode
                    {
                        Id = "main_ch9",
                        Code = "Chapter 9",
                        Title = "Stormwatch",
                        SubTitle = "The Flames of County Hillock",
                        Description = "An uprising in County Hillock ignites the rebellion of the Dublinn forces and their leader Eblana.",
                        NodeType = StoryNodeType.MainTheme,
                        ChapterId = "ch_9",
                        ActNumber = "3",
                        BannerUrl = $"{AVG_IMAGE_CDN_BASE}/avg_ep09.png",
                        Episodes = GetMainChapterEpisodes("main_9", () => GenerateChapterEpisodes(9, 1, 19))
                    },
                    new StoryNode
                    {
                        Id = "main_ch10",
                        Code = "Chapter 10",
                        Title = "Rebel's Blade",
                        SubTitle = "Londinium Under Occupation",
                        Description = "Rhodes Island and the Glasgow Gang infiltrate the occupied capital city of Londinium.",
                        NodeType = StoryNodeType.MainTheme,
                        ChapterId = "ch_10",
                        ActNumber = "3",
                        BannerUrl = $"{AVG_IMAGE_CDN_BASE}/avg_ep10.png",
                        Episodes = GetMainChapterEpisodes("main_10", () => GenerateChapterEpisodes(10, 1, 17))
                    },
                    new StoryNode
                    {
                        Id = "main_ch11",
                        Code = "Chapter 11",
                        Title = "Return to Mist",
                        SubTitle = "The Steam Knight Rises",
                        Description = "The awakening of the last Steam Knight of Victoria to shield the people of Londinium.",
                        NodeType = StoryNodeType.MainTheme,
                        ChapterId = "ch_11",
                        ActNumber = "3",
                        BannerUrl = $"{AVG_IMAGE_CDN_BASE}/avg_ep11.png",
                        Episodes = GetMainChapterEpisodes("main_11", () => GenerateChapterEpisodes(11, 1, 20))
                    },
                    new StoryNode
                    {
                        Id = "main_ch12",
                        Code = "Chapter 12",
                        Title = "All Quiet Under the Thunder",
                        SubTitle = "The Damazti Cluster",
                        Description = "Confronting the Damazti Cluster — an ancient shapeshifting organism threatening the allied resistance.",
                        NodeType = StoryNodeType.MainTheme,
                        ChapterId = "ch_12",
                        ActNumber = "3",
                        BannerUrl = $"{AVG_IMAGE_CDN_BASE}/avg_ep12.png",
                        Episodes = GetMainChapterEpisodes("main_12", () => GenerateChapterEpisodes(12, 1, 20))
                    },
                    new StoryNode
                    {
                        Id = "main_ch13",
                        Code = "Chapter 13",
                        Title = "The Root of Suffering",
                        SubTitle = "The Shard and The Sky",
                        Description = "The activation of the colossal war machine 'The Shard', threatening to obliterate surface civilization.",
                        NodeType = StoryNodeType.MainTheme,
                        ChapterId = "ch_13",
                        ActNumber = "3",
                        BannerUrl = $"{AVG_IMAGE_CDN_BASE}/avg_ep13.png",
                        Episodes = GetMainChapterEpisodes("main_13", () => GenerateChapterEpisodes(13, 1, 21))
                    },
                    new StoryNode
                    {
                        Id = "main_ch14",
                        Code = "Chapter 14",
                        Title = "Absolution Before the Sun",
                        SubTitle = "The Awakening of Babel",
                        Description = "An ancient war machine awakens beneath Londinium. The truth of the Doctor, Theresa, and the origin of humanity.",
                        NodeType = StoryNodeType.MainTheme,
                        ChapterId = "ch_14",
                        ActNumber = "3",
                        BannerUrl = $"{AVG_BG_CDN_BASE}/32_g10_kingrestcore.png",
                        Episodes = GetMainChapterEpisodes("main_14", () => GenerateChapterEpisodes(14, 1, 21))
                    }
                ],
                LinkedEvents =
                [
                    new StoryNode
                    {
                        Code = "SIDE STORY",
                        Title = "Lone Trail",
                        SubTitle = "Columbia Space Program",
                        Description = "Kristen Wright launches a space station, piercing Terra's false sky to open the cosmic frontier.",
                        NodeType = StoryNodeType.SideStory,
                        BannerUrl = GetEventBannerUrl("act30side"),
                        DefaultBgmKey = "m_bat_act25side_01",
                        YouTubePvId = "U_laI-G21fo",
                        Episodes =
                        [
                            new StoryEpisodeInfo { StoryId = "cw_1", StoryCode = "CW-1", StoryName = "First Flight", StoryPath = "activities/act30side/level_act30side_01" },
                            new StoryEpisodeInfo { StoryId = "cw_5", StoryCode = "CW-5", StoryName = "The Barrier", StoryPath = "activities/act25side/level_act25side_05" },
                            new StoryEpisodeInfo { StoryId = "cw_10", StoryCode = "CW-10", StoryName = "Into the Stars", StoryPath = "activities/act25side/level_act25side_10" }
                        ],
                        ChildRecords =
                        [
                            new StoryNode { Id = "rec_muel", Code = "RECORD", Title = "Muelsyse: Water and Sky", RelatedOperatorId = "char_242_otter", NodeType = StoryNodeType.OperatorRecord }
                        ]
                    },
                    new StoryNode
                    {
                        Id = "act34side",
                        Code = "INTERLUDE",
                        Title = "Babel",
                        SubTitle = "Origin of the Doctor",
                        Description = "The origins of Babel, exploring the ancient Doctor, Queen Theresa, and Kal'tsit.",
                        NodeType = StoryNodeType.Intermezzi,
                        BannerUrl = GetEventBannerUrl("act34side"),
                        DefaultBgmKey = "m_dia_babel",
                        YouTubePvId = "ptTcDSQF8nw",
                        Episodes =
                        [
                            new StoryEpisodeInfo { StoryId = "bb_1", StoryCode = "BB-1", StoryName = "The Black Crown", StoryPath = "activities/act34side/level_act34side_01" },
                            new StoryEpisodeInfo { StoryId = "bb_5", StoryCode = "BB-5", StoryName = "Sarkaz Tears", StoryPath = "activities/act34side/level_act34side_05" },
                            new StoryEpisodeInfo { StoryId = "bb_10", StoryCode = "BB-10", StoryName = "The Sarcophagus", StoryPath = "activities/act34side/level_act34side_10" }
                        ],
                        ChildRecords =
                        [
                            new StoryNode { Id = "rec_kal", Code = "RECORD", Title = "Kal'tsit: The Thousand Years", RelatedOperatorId = "char_003_kalts", NodeType = StoryNodeType.OperatorRecord }
                        ]
                    },
                    new StoryNode
                    {
                        Id = "act28side",
                        Code = "SIDE STORY",
                        Title = "Il Siracusano",
                        SubTitle = "The Wolf and The Mafia",
                        Description = "The power struggle among the twelve Mafia families of the subterranean city-state of Siracusa.",
                        NodeType = StoryNodeType.SideStory,
                        BannerUrl = GetEventBannerUrl("act28side"),
                        YouTubePvId = "OKNlnmqGd9A",
                        Episodes =
                        [
                            new StoryEpisodeInfo { StoryId = "is_1", StoryCode = "IS-1", StoryName = "Famiglia", StoryPath = "activities/act28side/level_act28side_01" },
                            new StoryEpisodeInfo { StoryId = "is_10", StoryCode = "IS-10", StoryName = "The Lone Wolf", StoryPath = "activities/act28side/level_act28side_10" }
                        ],
                        ChildRecords =
                        [
                            new StoryNode { Id = "rec_tex_alt", Code = "RECORD", Title = "Texas: The Omertà", RelatedOperatorId = "char_102_texas", NodeType = StoryNodeType.OperatorRecord }
                        ]
                    },
                    new StoryNode
                    {
                        Id = "act20side",
                        Code = "SIDE STORY",
                        Title = "Near Light",
                        SubTitle = "The Radiant Knight",
                        Description = "The pinnacle of the Kazimierz Major tournament and Nearl's radiance liberating the Infected.",
                        NodeType = StoryNodeType.SideStory,
                        BannerUrl = GetEventBannerUrl("act20side"),
                        YouTubePvId = "7qS2N8P-OMQ",
                        Episodes =
                        [
                            new StoryEpisodeInfo { StoryId = "nl_1", StoryCode = "NL-1", StoryName = "Knight's Arena", StoryPath = "activities/act20side/level_act20side_01" },
                            new StoryEpisodeInfo { StoryId = "nl_10", StoryCode = "NL-10", StoryName = "Radiance", StoryPath = "activities/act20side/level_act20side_10" }
                        ],
                        ChildRecords =
                        [
                            new StoryNode { Id = "rec_nearl", Code = "RECORD", Title = "Nearl: The Radiant Knight", RelatedOperatorId = "char_148_nearl", NodeType = StoryNodeType.OperatorRecord }
                        ]
                    }
                ]
            };
        }

        private StoryActGroup BuildAct4Group()
        {
            return new StoryActGroup
            {
                ActId = "act_4",
                ActTitle = "Act 4: The Horizon & New Epoch",
                ActDescription = "Chapters 15 - 16: The post-war landscape of Terra, the collapse of Londinium's old order, and humanity's frontier crisis.",
                MainNodes =
                [
                    new StoryNode
                    {
                        Id = "main_ch15",
                        Code = "Chapter 15",
                        Title = "Dissociative Recombination",
                        SubTitle = "Post-War Terra Frontier",
                        Description = "The post-Londinium geopolitical aftermath and the rising new frontier crisis across Terra.",
                        NodeType = StoryNodeType.MainTheme,
                        ChapterId = "ch_15",
                        ActNumber = "4",
                        BannerUrl = $"{AVG_BG_CDN_BASE}/32_g10_kingrestcore.png",
                        Episodes = GetMainChapterEpisodes("main_15", () => GenerateChapterEpisodes(15, 1, 25))
                    },
                    new StoryNode
                    {
                        Id = "main_ch16",
                        Code = "Chapter 16",
                        Title = "Abnormal Spectrum",
                        SubTitle = "The Collapsal Horizon",
                        Description = "A profound Catastrophic phenomenon across the frontier threatens the fundamental fabric of civilization.",
                        NodeType = StoryNodeType.MainTheme,
                        ChapterId = "ch_16",
                        ActNumber = "4",
                        BannerUrl = $"{AVG_IMAGE_CDN_BASE}/avg_ep14.png",
                        Episodes = GetMainChapterEpisodes("main_16", () => GenerateChapterEpisodes(16, 1, 26))
                    }
                ],
                LinkedEvents = []
            };
        }

        private StoryActGroup BuildLimitedEventsGroup()
        {
            return new StoryActGroup
            {
                ActId = "act_limited",
                ActTitle = "Celebration & Limited Events",
                ActDescription = "Major festival and anniversary operations across Terra: Iberian abyssal waters, Durin underground realms, Siesta volcanoes, Leithanien twin spires, and Yan sovereign domains.",
                MainNodes = [],
                LinkedEvents =
                [
                    new StoryNode
                    {
                        Id = "act18side",
                        Code = "LIMITED EVENT",
                        Title = "Stultifera Navis",
                        SubTitle = "The Golden Age Will Return Again",
                        Description = "The expedition to find the lost Iberian dreadnought Stultifera Navis and uncover the truth behind the First Profound Silence.",
                        NodeType = StoryNodeType.SideStory,
                        BannerUrl = $"{CHAR_SPLASH_BASE}/char_1023_ghost2_2.png",
                        DefaultBgmKey = "m_bat_act17side_01",
                        Episodes =
                        [
                            new StoryEpisodeInfo { StoryId = "sn_1", StoryCode = "SN-1", StoryName = "Iberian Coast", StoryPath = "activities/act18side/level_act18side_01" },
                            new StoryEpisodeInfo { StoryId = "sn_5", StoryCode = "SN-5", StoryName = "Dreadnought's Wake", StoryPath = "activities/act18side/level_act18side_05" },
                            new StoryEpisodeInfo { StoryId = "sn_10", StoryCode = "SN-10", StoryName = "The Golden Age", StoryPath = "activities/act18side/level_act18side_10" }
                        ],
                        ChildRecords =
                        [
                            new StoryNode { Id = "rec_ghost2", Code = "RECORD", Title = "Specter the Unchained: The Golden Dream", RelatedOperatorId = "char_1023_ghost2", NodeType = StoryNodeType.OperatorRecord },
                            new StoryNode { Id = "rec_irene", Code = "RECORD", Title = "Irene: Inquisitor's Lantern", RelatedOperatorId = "char_4009_irene", NodeType = StoryNodeType.OperatorRecord }
                        ]
                    },
                    new StoryNode
                    {
                        Id = "act21side",
                        Code = "LIMITED EVENT",
                        Title = "Ideal City: Endless Carnival",
                        SubTitle = "The Underground Durin Realm",
                        Description = "Gavial, Eunectes, and Tomimi visit the underground Durin city of Zeruertza for a vibrant mechanical symposium and carnival.",
                        NodeType = StoryNodeType.SideStory,
                        BannerUrl = $"{CHAR_SPLASH_BASE}/char_1026_gvial2_2.png",
                        DefaultBgmKey = "m_avg_normal",
                        Episodes =
                        [
                            new StoryEpisodeInfo { StoryId = "ic_1", StoryCode = "IC-1", StoryName = "Welcome to Zeruertza", StoryPath = "activities/act21side/level_act21side_01" },
                            new StoryEpisodeInfo { StoryId = "ic_5", StoryCode = "IC-5", StoryName = "Underground Waterway", StoryPath = "activities/act21side/level_act21side_05" },
                            new StoryEpisodeInfo { StoryId = "ic_9", StoryCode = "IC-9", StoryName = "Endless Celebration", StoryPath = "activities/act21side/level_act21side_09" }
                        ],
                        ChildRecords =
                        [
                            new StoryNode { Id = "rec_gvial2", Code = "RECORD", Title = "Gavial the Invincible: Chief of Acahualla", RelatedOperatorId = "char_1026_gvial2", NodeType = StoryNodeType.OperatorRecord }
                        ]
                    },
                    new StoryNode
                    {
                        Id = "act27side",
                        Code = "LIMITED EVENT",
                        Title = "So Long, Adele",
                        SubTitle = "The Gentle Sheep and the Hot Spring",
                        Description = "Eyjafjalla visits Siesta's volcanic region to research the mysterious Dolly and discover the musical echoes left by her late parents.",
                        NodeType = StoryNodeType.SideStory,
                        BannerUrl = $"{CHAR_SPLASH_BASE}/char_1031_slbell_2.png",
                        DefaultBgmKey = "m_avg_calm",
                        Episodes =
                        [
                            new StoryEpisodeInfo { StoryId = "sl_1", StoryCode = "SL-1", StoryName = "Summer Breeze", StoryPath = "activities/act27side/level_act27side_01" },
                            new StoryEpisodeInfo { StoryId = "sl_5", StoryCode = "SL-5", StoryName = "Volcanic Melody", StoryPath = "activities/act27side/level_act27side_05" },
                            new StoryEpisodeInfo { StoryId = "sl_8", StoryCode = "SL-8", StoryName = "Farewell, Adele", StoryPath = "activities/act27side/level_act27side_08" }
                        ],
                        ChildRecords =
                        [
                            new StoryNode { Id = "rec_eyja2", Code = "RECORD", Title = "Eyjafjalla: The Gentle Echo", RelatedOperatorId = "char_1031_slbell", NodeType = StoryNodeType.OperatorRecord }
                        ]
                    },
                    new StoryNode
                    {
                        Id = "act29side",
                        Code = "LIMITED EVENT",
                        Title = "Zwillingstürme im Herbst",
                        SubTitle = "The Spire of Twilight & The Empress",
                        Description = "In the heart of Leithanien, the twin spires resound with the lingering melody of the Witch King, awakening ancient Originium arts.",
                        NodeType = StoryNodeType.SideStory,
                        BannerUrl = $"{CHAR_SPLASH_BASE}/char_4098_vvana_2.png",
                        DefaultBgmKey = "m_avg_distressed",
                        Episodes =
                        [
                            new StoryEpisodeInfo { StoryId = "zt_1", StoryCode = "ZT-1", StoryName = "Autumn Sonata", StoryPath = "activities/act29side/level_act29side_01" },
                            new StoryEpisodeInfo { StoryId = "zt_5", StoryCode = "ZT-5", StoryName = "Discordant Notes", StoryPath = "activities/act29side/level_act29side_05" },
                            new StoryEpisodeInfo { StoryId = "zt_9", StoryCode = "ZT-9", StoryName = "The Final Movement", StoryPath = "activities/act29side/level_act29side_09" }
                        ],
                        ChildRecords =
                        [
                            new StoryNode { Id = "rec_viviana", Code = "RECORD", Title = "Viviana: The Candle Knight's Elegy", RelatedOperatorId = "char_4098_vvana", NodeType = StoryNodeType.OperatorRecord },
                            new StoryNode { Id = "rec_virtuosa", Code = "RECORD", Title = "Virtuosa: Requiem of Free Will", RelatedOperatorId = "char_245_cello", NodeType = StoryNodeType.OperatorRecord }
                        ]
                    },
                    new StoryNode
                    {
                        Id = "act22side",
                        Code = "LIMITED EVENT",
                        Title = "Where Vernal Winds Will Never Blow",
                        SubTitle = "The Martial Grandeur of Yumen",
                        Description = "Chongyue, the eldest Sui sibling, defends the nomadic fortress of Yumen against invading collapsals and sovereign beasts.",
                        NodeType = StoryNodeType.SideStory,
                        BannerUrl = $"{CHAR_SPLASH_BASE}/char_2024_chyue_2.png",
                        DefaultBgmKey = "m_bat_chernobog",
                        Episodes =
                        [
                            new StoryEpisodeInfo { StoryId = "wb_1", StoryCode = "WB-1", StoryName = "Winds of Yumen", StoryPath = "activities/act22side/level_act22side_01" },
                            new StoryEpisodeInfo { StoryId = "wb_5", StoryCode = "WB-5", StoryName = "Clash of Blades", StoryPath = "activities/act22side/level_act22side_05" },
                            new StoryEpisodeInfo { StoryId = "wb_9", StoryCode = "WB-9", StoryName = "Endless Horizon", StoryPath = "activities/act22side/level_act22side_08" }
                        ],
                        ChildRecords =
                        [
                            new StoryNode { Id = "rec_chongyue", Code = "RECORD", Title = "Chongyue: The Way of the Blade", RelatedOperatorId = "char_2024_chyue", NodeType = StoryNodeType.OperatorRecord }
                        ]
                    },
                    new StoryNode
                    {
                        Id = "act32side",
                        Code = "LIMITED EVENT",
                        Title = "Here A People Sows",
                        SubTitle = "The Granary of Great Yan",
                        Description = "The harvest cycle of Dahuang and the sacred grain rites of the Sui sibling Shu to ensure fertile soil for the common people.",
                        NodeType = StoryNodeType.SideStory,
                        BannerUrl = $"{CHAR_SPLASH_BASE}/char_2025_shu_2.png",
                        DefaultBgmKey = "m_avg_warm",
                        Episodes =
                        [
                            new StoryEpisodeInfo { StoryId = "hs_1", StoryCode = "HS-1", StoryName = "Spring Plow", StoryPath = "activities/act32side/level_act32side_01" },
                            new StoryEpisodeInfo { StoryId = "hs_5", StoryCode = "HS-5", StoryName = "The Great Flood", StoryPath = "activities/act32side/level_act32side_05" },
                            new StoryEpisodeInfo { StoryId = "hs_9", StoryCode = "HS-9", StoryName = "Golden Harvest", StoryPath = "activities/act32side/level_act32side_09" }
                        ],
                        ChildRecords =
                        [
                            new StoryNode { Id = "rec_shu", Code = "RECORD", Title = "Shu: Seeds of Life", RelatedOperatorId = "char_2025_shu", NodeType = StoryNodeType.OperatorRecord }
                        ]
                    },
                    new StoryNode
                    {
                        Id = "act15side",
                        Code = "LIMITED EVENT",
                        Title = "Dossoles Holiday",
                        SubTitle = "The Tequila & Cantabile Conspiracy",
                        Description = "Ch'en leaves Lungmen to spend a summer vacation in Dossoles, only to be embroiled in Mayor Candela Sanchez's political machinations.",
                        NodeType = StoryNodeType.SideStory,
                        BannerUrl = $"{CHAR_SPLASH_BASE}/char_010_chen_2.png",
                        DefaultBgmKey = "m_sys_act12side",
                        Episodes =
                        [
                            new StoryEpisodeInfo { StoryId = "dh_1", StoryCode = "DH-1", StoryName = "Holiday in the Sun", StoryPath = "activities/act15side/level_act15side_01" },
                            new StoryEpisodeInfo { StoryId = "dh_5", StoryCode = "DH-5", StoryName = "Waterfight Carnival", StoryPath = "activities/act15side/level_act15side_05" },
                            new StoryEpisodeInfo { StoryId = "dh_9", StoryCode = "DH-9", StoryName = "Sunset Cocktail", StoryPath = "activities/act15side/level_act15side_09" }
                        ],
                        ChildRecords =
                        [
                            new StoryNode { Id = "rec_chen2", Code = "RECORD", Title = "Ch'en: Lungmen's Vanguard", RelatedOperatorId = "char_010_chen", NodeType = StoryNodeType.OperatorRecord }
                        ]
                    }
                ]
            };
        }

        private StoryActGroup BuildGameModesLoreGroup()
        {
            return new StoryActGroup
            {
                ActId = "act_gamemodes",
                ActTitle = "Game Modes & Alternate Timelines (IS & RA)",
                ActDescription = "Alternate chronicles, deep subterranean explorations, Seaborn futures, northern demons, and territorial conquest across Terra.",
                MainNodes = [],
                LinkedEvents =
                [
                    new StoryNode
                    {
                        Id = "is_1_ceobe",
                        Code = "IS #1",
                        Title = "Ceobe's Fungimist",
                        SubTitle = "The Honey Biscuit Odyssey",
                        Description = "Ceobe accidentally consumes hallucinogenic wild mushrooms in the jungle and embarks on a whimsical, mythical journey through Terra's lore.",
                        NodeType = StoryNodeType.SideStory,
                        BannerUrl = GetEventBannerUrl("act12d0"),
                        DefaultBgmKey = "m_avg_normal",
                        Episodes =
                        [
                            new StoryEpisodeInfo { StoryId = "is1_1", StoryCode = "IS1-1", StoryName = "Fungus Illusion", StoryPath = "activities/act12d0/level_act12d0_01" },
                            new StoryEpisodeInfo { StoryId = "is1_end1", StoryCode = "IS1-ED", StoryName = "The Golden Sky", StoryPath = "activities/act12d0/level_act12d0_06" }
                        ],
                        ChildRecords =
                        [
                            new StoryNode { Id = "rec_ceobe", Code = "RECORD", Title = "Ceobe: Honey Biscuit Dream", RelatedOperatorId = "char_2013_cerber", NodeType = StoryNodeType.OperatorRecord }
                        ]
                    },
                    new StoryNode
                    {
                        Id = "is_2_phantom",
                        Code = "IS #2",
                        Title = "Phantom & Crimson Solitaire",
                        SubTitle = "The Phantom of the Opera & Crimson Troupe",
                        Description = "Lucian (Phantom) descends into the twisted Gothic depths of the Crimson Troupe's castle, haunted by memories of his past.",
                        NodeType = StoryNodeType.SideStory,
                        BannerUrl = GetEventBannerUrl("act15side"),
                        DefaultBgmKey = "m_avg_distressed",
                        Episodes =
                        [
                            new StoryEpisodeInfo { StoryId = "is2_ed1", StoryCode = "Ending 1", StoryName = "Curtain Call: The Final Soliloquy", StoryPath = "obt/roguelike/ro1/level_rogue1_ending_1" },
                            new StoryEpisodeInfo { StoryId = "is2_ed2", StoryCode = "Ending 2", StoryName = "A Midsummer Night's Nightmare", StoryPath = "obt/roguelike/ro1/level_rogue1_ending_2" },
                            new StoryEpisodeInfo { StoryId = "is2_ed3", StoryCode = "Ending 3", StoryName = "The Grand Puppeteer", StoryPath = "obt/roguelike/ro1/level_rogue1_ending_3" },
                            new StoryEpisodeInfo { StoryId = "is2_ed4", StoryCode = "Ending 4", StoryName = "Silent Reverie", StoryPath = "obt/roguelike/ro1/level_rogue1_ending_4" }
                        ],
                        ChildRecords =
                        [
                            new StoryNode { Id = "rec_phantom", Code = "RECORD", Title = "Phantom: The Scarlet Velvet", RelatedOperatorId = "char_250_phatom", NodeType = StoryNodeType.OperatorRecord }
                        ]
                    },
                    new StoryNode
                    {
                        Id = "is_3_mizuki",
                        Code = "IS #3",
                        Title = "Mizuki & Caerula Arbor",
                        SubTitle = "The Many Fates of the Seaborn Invasion",
                        Description = "An alternate future exploring the total sublimation of Terra under the Seaborn swarm and Mizuki's ascendance as an Abyssal Deity.",
                        NodeType = StoryNodeType.SideStory,
                        BannerUrl = GetEventBannerUrl("act18side"),
                        DefaultBgmKey = "m_bat_act17side_01",
                        Episodes =
                        [
                            new StoryEpisodeInfo { StoryId = "is3_ed1", StoryCode = "Ending 1", StoryName = "Sublimation: The Sleeping City", StoryPath = "obt/roguelike/ro2/level_rogue2_ending_1" },
                            new StoryEpisodeInfo { StoryId = "is3_ed2", StoryCode = "Ending 2", StoryName = "The Silent Cavern", StoryPath = "obt/roguelike/ro2/level_rogue2_ending_2" },
                            new StoryEpisodeInfo { StoryId = "is3_ed3", StoryCode = "Ending 3", StoryName = "Echoes of the Blue", StoryPath = "obt/roguelike/ro2/level_rogue2_ending_3" },
                            new StoryEpisodeInfo { StoryId = "is3_ed4", StoryCode = "Ending 4", StoryName = "The Prophet's Departure", StoryPath = "obt/roguelike/ro2/level_rogue2_ending_4" }
                        ],
                        ChildRecords =
                        [
                            new StoryNode { Id = "rec_mizuki", Code = "RECORD", Title = "Mizuki: The Ocean's Heart", RelatedOperatorId = "char_437_mizuki", NodeType = StoryNodeType.OperatorRecord }
                        ]
                    },
                    new StoryNode
                    {
                        Id = "is_4_sami",
                        Code = "IS #4",
                        Title = "Expeditions Joklumarkar",
                        SubTitle = "The Collapsals of the Frozen North",
                        Description = "Magallan, Typhon, and the Sami Snowpriests venture deep into the icy wasteland to battle otherworldly Collapsals and demons.",
                        NodeType = StoryNodeType.SideStory,
                        BannerUrl = GetEventBannerUrl("act29side"),
                        DefaultBgmKey = "m_avg_loneliness",
                        Episodes =
                        [
                            new StoryEpisodeInfo { StoryId = "is4_ed1", StoryCode = "Ending 1", StoryName = "Beyond the Icecap", StoryPath = "obt/roguelike/ro3/level_rogue3_ending_1" },
                            new StoryEpisodeInfo { StoryId = "is4_ed2", StoryCode = "Ending 2", StoryName = "The Whispering Star", StoryPath = "obt/roguelike/ro3/level_rogue3_ending_2" },
                            new StoryEpisodeInfo { StoryId = "is4_ed3", StoryCode = "Ending 3", StoryName = "Endless Snowfield", StoryPath = "obt/roguelike/ro3/level_rogue3_ending_3" },
                            new StoryEpisodeInfo { StoryId = "is4_ed4", StoryCode = "Ending 4", StoryName = "The Stargazer's Grave", StoryPath = "obt/roguelike/ro3/level_rogue3_ending_4" }
                        ],
                        ChildRecords =
                        [
                            new StoryNode { Id = "rec_typhon", Code = "RECORD", Title = "Typhon: Hunter of the Joklumarkar", RelatedOperatorId = "char_2012_typhon", NodeType = StoryNodeType.OperatorRecord }
                        ]
                    },
                    new StoryNode
                    {
                        Id = "is_5_sarkaz",
                        Code = "IS #5",
                        Title = "Sarkaz's Furnaceside Fables",
                        SubTitle = "The Eternal Hearth of Kazdel",
                        Description = "The ancient lore of the Sarkaz race, their tragic migrations, their royal courts, and the mythical fire of Kazdel.",
                        NodeType = StoryNodeType.SideStory,
                        BannerUrl = GetEventBannerUrl("act38side"),
                        DefaultBgmKey = "m_dia_babel",
                        Episodes =
                        [
                            new StoryEpisodeInfo { StoryId = "is5_entry", StoryCode = "Prologue", StoryName = "Fables of the Hearth", StoryPath = "obt/roguelike/ro4/level_rogue4_entry" },
                            new StoryEpisodeInfo { StoryId = "is5_ed1", StoryCode = "Ending 1", StoryName = "The Broken Crown", StoryPath = "obt/roguelike/ro4/level_rogue4_ending_1" },
                            new StoryEpisodeInfo { StoryId = "is5_ed2", StoryCode = "Ending 2", StoryName = "Song of the Mercenary", StoryPath = "obt/roguelike/ro4/level_rogue4_ending_2" },
                            new StoryEpisodeInfo { StoryId = "is5_ed3", StoryCode = "Ending 3", StoryName = "The Immortal Flame", StoryPath = "obt/roguelike/ro4/level_rogue4_ending_3" }
                        ],
                        ChildRecords =
                        [
                            new StoryNode { Id = "rec_hoederer", Code = "RECORD", Title = "Hoederer: The Old Veteran", RelatedOperatorId = "char_4088_hoeder", NodeType = StoryNodeType.OperatorRecord }
                        ]
                    },
                    new StoryNode
                    {
                        Id = "ra_1_desert",
                        Code = "RECLAMATION ALGORITHM",
                        Title = "Tales Within the Sand",
                        SubTitle = "Territorial Survival in Sargon's Desert",
                        Description = "Establishing forward operational bases, gathering raw minerals, and defending nomadic settlements against ferocious desert bandits.",
                        NodeType = StoryNodeType.SideStory,
                        BannerUrl = GetEventBannerUrl("act23side"),
                        DefaultBgmKey = "m_bat_act13side_01",
                        Episodes =
                        [
                            new StoryEpisodeInfo { StoryId = "ra_1", StoryCode = "RA-1", StoryName = "Desert Encampment", StoryPath = "activities/act23side/level_act23side_01" },
                            new StoryEpisodeInfo { StoryId = "ra_5", StoryCode = "RA-5", StoryName = "Bandit Incursion", StoryPath = "activities/act23side/level_act23side_05" }
                        ],
                        ChildRecords =
                        [
                            new StoryNode { Id = "rec_eunectes", Code = "RECORD", Title = "Eunectes: Desert Metallurgy", RelatedOperatorId = "char_416_zumama", NodeType = StoryNodeType.OperatorRecord }
                        ]
                    }
                ]
            };
        }

        private static List<StoryNode>? _cachedSpecialOps = null;
        private static List<StoryNode>? _cachedPublicAffairs = null;
        private static readonly Dictionary<string, List<StoryEpisodeInfo>> _cachedMainChapterEpisodes = new(StringComparer.OrdinalIgnoreCase);
        private static readonly SemaphoreSlim _storyReviewLock = new(1, 1);

        private static List<StoryEpisodeInfo> GetMainChapterEpisodes(string chapterKey, Func<List<StoryEpisodeInfo>> fallbackFactory)
        {
            if (_cachedMainChapterEpisodes.TryGetValue(chapterKey, out var eps) && eps.Count > 0)
            {
                return eps;
            }
            return fallbackFactory();
        }

        private static bool ContainsChinese(string? text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            foreach (char c in text)
            {
                if (c >= 0x4E00 && c <= 0x9FFF) return true;
            }
            return false;
        }

        private static readonly Dictionary<string, (string EnTitle, string EnSubtitle)> KnownEventTranslations = new(StringComparer.OrdinalIgnoreCase)
        {
            ["act19mini"] = ("Mirrors of the Past", "Reflections of Ancient Yan & Memory Fragments"),
            ["act20mini"] = ("Crossroads", "Siracusa Underworld & Modernization Chronicles"),
            ["act21mini"] = ("Jungle Crux", "Acahualla Rainforest & Sargon Expedition"),
            ["act22mini"] = ("Beyond the Clouds", "Columbia Aerospace & Skyward Odyssey"),
            ["act23mini"] = ("Echoes of History", "Victoria Archives & Forgotten Heroes"),
            ["act44side"] = ("In the Dust", "Columbia Scientific Expedition"),
            ["act45side"] = ("Castle of Dreams", "BanG Dream! Ave Mujica Collaboration"),
            ["act46side"] = ("Snowbound Ascent 1101", "Kjerag Modernization & Mountain Chronicle"),
            ["act47side"] = ("Promised Land", "Rim Billiton Frontier Campaign"),
            ["act48side"] = ("Vengeance of Janus", "Laterano & Siracusa Chronicle"),
            ["act49side"] = ("Farewell to Sui", "Great Yan Sui Sibling Odyssey"),
            ["act50side"] = ("Thunder and Bubbles", "Higashi Internal Conflict"),
            ["act51side"] = ("We, the People", "Victoria Worker Resistance"),
            ["act52side"] = ("Yesterday's Sea", "Iberia Deep Sea Voyage"),
            ["act53side"] = ("Until Terra Becomes an Orange", "Columbia Frontier Expedition"),
            ["act54side"] = ("Walking on Water in Moonlight", "Yan Floating Isle Legend")
        };

        private static readonly Dictionary<string, string> KnownEpisodeTranslations = new(StringComparer.OrdinalIgnoreCase)
        {
            // act19mini: Mirrors of the Past
            ["activities/act19mini/level_act19mini_st01"] = "Master Hu",
            ["activities/act19mini/level_act19mini_st02"] = "Mr. Pu",
            ["activities/act19mini/level_act19mini_st03"] = "The Story of the Stone",
            ["activities/act19mini/level_act19mini_st04"] = "White Brocade",
            ["activities/act19mini/level_act19mini_st05"] = "The Lost Swordsman",
            ["activities/act19mini/level_act19mini_st06"] = "Reaching the Peak",
            ["activities/act19mini/level_act19mini_st07"] = "Chronicles of the Town",

            // act20mini: Crossroads
            ["activities/act20mini/level_act20mini_st01"] = "The Red Wine Murder Case",
            ["activities/act20mini/level_act20mini_st02"] = "Business Acumen",
            ["activities/act20mini/level_act20mini_st03"] = "Witness",
            ["activities/act20mini/level_act20mini_st04"] = "Collision",
            ["activities/act20mini/level_act20mini_st05"] = "Unheard Melody",
            ["activities/act20mini/level_act20mini_st06"] = "The New Order",

            // act21mini: Jungle Crux
            ["activities/act21mini/level_act21mini_st01"] = "Soil Pathology",
            ["activities/act21mini/level_act21mini_st02"] = "Degenerative Hound Disease",
            ["activities/act21mini/level_act21mini_st03"] = "Banana Hemorrhagic Fever",
            ["activities/act21mini/level_act21mini_st04"] = "Obligate Parasitism",
            ["activities/act21mini/level_act21mini_st05"] = "Fever and the City",
            ["activities/act21mini/level_act21mini_st06"] = "Pandemic",
            ["activities/act21mini/level_act21mini_st07"] = "Wanderlust",

            // act45side: Castle of Dreams (Ave Mujica)
            ["activities/act45side/level_act45side_st01"] = "Crossroads Traffic Light",
            ["activities/act45side/level_act45side_01_beg"] = "Dream by the Grille Window",
            ["activities/act45side/level_act45side_01_end"] = "Dream by the Grille Window",
            ["activities/act45side/level_act45side_02_beg"] = "Both Ends of the Silent Corridor",
            ["activities/act45side/level_act45side_02_end"] = "Both Ends of the Silent Corridor",
            ["activities/act45side/level_act45side_03_beg"] = "Radiance in the Music Room",
            ["activities/act45side/level_act45side_03_end"] = "Radiance in the Music Room",
            ["activities/act45side/level_act45side_04_beg"] = "Labyrinth of the Guest Room",
            ["activities/act45side/level_act45side_04_end"] = "Labyrinth of the Guest Room",
            ["activities/act45side/level_act45side_05_beg"] = "Invitation to the Ball",
            ["activities/act45side/level_act45side_05_end"] = "Invitation to the Ball",
            ["activities/act45side/level_act45side_06_beg"] = "Echoing Hall",
            ["activities/act45side/level_act45side_06_end"] = "Echoing Hall",
            ["activities/act45side/level_act45side_07_beg"] = "Eternal & Splendid Collection",
            ["activities/act45side/level_act45side_07_end"] = "Eternal & Splendid Collection",
            ["activities/act45side/level_act45side_08_beg"] = "The Opening of the Fairy Tale",
            ["activities/act45side/level_act45side_08_end"] = "The Opening of the Fairy Tale"
        };

        private sealed class StoryReviewCachePayload
        {
            public List<StoryNode> SpecialOps { get; set; } = [];
            public List<StoryNode> PublicAffairs { get; set; } = [];
            public Dictionary<string, List<StoryEpisodeInfo>> MainChapterEpisodes { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        }

        private async Task<string> FetchFirstAvailableJsonAsync(string[] urls, int timeoutMs = 8000)
        {
            foreach (var url in urls)
            {
                var content = await FetchTextWithTimeoutAsync(url, timeoutMs);
                if (!string.IsNullOrWhiteSpace(content))
                {
                    return content;
                }
            }
            return string.Empty;
        }

        private async Task<(List<StoryNode> SpecialOps, List<StoryNode> PublicAffairs)> LoadOfficialStoryReviewDataAsync()
        {
            if (_cachedSpecialOps != null && _cachedPublicAffairs != null)
            {
                return (_cachedSpecialOps, _cachedPublicAffairs);
            }

            await _storyReviewLock.WaitAsync();
            try
            {
                if (_cachedSpecialOps != null && _cachedPublicAffairs != null)
                {
                    return (_cachedSpecialOps, _cachedPublicAffairs);
                }

                string parsedCacheFile = Path.Combine(StoryCacheDir, "story_review_parsed_cache.json");
                var cacheJsonOpts = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };

                // 0. Check local disk cache first (valid for 24 hours) for instant <15ms startup
                if (File.Exists(parsedCacheFile) && File.GetLastWriteTimeUtc(parsedCacheFile) > DateTime.UtcNow.AddHours(-24))
                {
                    try
                    {
                        var diskJson = await File.ReadAllTextAsync(parsedCacheFile, System.Text.Encoding.UTF8);
                        var payload = JsonSerializer.Deserialize<StoryReviewCachePayload>(diskJson, cacheJsonOpts);
                        if (payload != null && payload.SpecialOps.Count > 0)
                        {
                            _cachedSpecialOps = payload.SpecialOps;
                            _cachedPublicAffairs = payload.PublicAffairs ?? [];
                            if (payload.MainChapterEpisodes != null)
                            {
                                foreach (var kvp in payload.MainChapterEpisodes)
                                {
                                    _cachedMainChapterEpisodes[kvp.Key] = kvp.Value;
                                }
                            }
                            _logger.LogInformation("[Story Review Cache Hit] Loaded {SpecialCount} Special Ops & {PublicCount} Public Affairs from disk cache.",
                                _cachedSpecialOps.Count, _cachedPublicAffairs.Count);
                            return (_cachedSpecialOps, _cachedPublicAffairs);
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogDebug(ex, "[Story Review Cache] Failed to read disk cache, falling back to remote fetch.");
                    }
                }

                var specialOps = new List<StoryNode>();
                var publicAffairs = new List<StoryNode>();

                // 1 & 2. Fetch EN and CN tables IN PARALLEL, prioritizing fast jsDelivr CDN before raw.githubusercontent.com
                string[] enUrls =
                [
                    "https://cdn.jsdelivr.net/gh/Kengxxiao/ArknightsGameData_YoStar@main/en_US/gamedata/excel/story_review_table.json",
                    "https://raw.githubusercontent.com/Kengxxiao/ArknightsGameData_YoStar/main/en_US/gamedata/excel/story_review_table.json"
                ];

                string[] cnUrls =
                [
                    "https://cdn.jsdelivr.net/gh/Kengxxiao/ArknightsGameData@master/zh_CN/gamedata/excel/story_review_table.json",
                    "https://raw.githubusercontent.com/Kengxxiao/ArknightsGameData/master/zh_CN/gamedata/excel/story_review_table.json"
                ];

                var enFetchTask = FetchFirstAvailableJsonAsync(enUrls, 8000);
                var cnFetchTask = FetchFirstAvailableJsonAsync(cnUrls, 8000);
                await Task.WhenAll(enFetchTask, cnFetchTask);

                string enJson = await enFetchTask;
                string cnJson = await cnFetchTask;

                // Parse EN lookups if available
                var enEventNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                var enEpisodes = new Dictionary<string, (string Code, string Name, string AvgTag)>(StringComparer.OrdinalIgnoreCase);

                if (!string.IsNullOrWhiteSpace(enJson))
                {
                    try
                    {
                        using var enDoc = JsonDocument.Parse(enJson);
                        foreach (var prop in enDoc.RootElement.EnumerateObject())
                        {
                            var item = prop.Value;
                            if (item.TryGetProperty("name", out var n) && !string.IsNullOrWhiteSpace(n.GetString()))
                            {
                                enEventNames[prop.Name] = n.GetString()!;
                            }

                            if (item.TryGetProperty("infoUnlockDatas", out var datas) && datas.ValueKind == JsonValueKind.Array)
                            {
                                foreach (var epElem in datas.EnumerateArray())
                                {
                                    string sCode = epElem.TryGetProperty("storyCode", out var c) ? c.GetString() ?? "" : "";
                                    string sName = epElem.TryGetProperty("storyName", out var nm) ? nm.GetString() ?? "" : "";
                                    string sTxt = epElem.TryGetProperty("storyTxt", out var t) ? t.GetString() ?? "" : "";
                                    string sTag = epElem.TryGetProperty("avgTag", out var tg) ? tg.GetString() ?? "" : "";

                                    if (!string.IsNullOrEmpty(sTxt))
                                    {
                                        enEpisodes[sTxt] = (sCode, sName, sTag);
                                    }
                                }
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "[Story Parser] Error parsing EN story_review_table.json");
                    }
                }

                // Choose master JSON (prefer CN for complete list, fallback to EN)
                string masterJson = !string.IsNullOrWhiteSpace(cnJson) ? cnJson : enJson;

                if (!string.IsNullOrWhiteSpace(masterJson))
                {
                    try
                    {
                        using var doc = JsonDocument.Parse(masterJson);
                        foreach (var prop in doc.RootElement.EnumerateObject())
                        {
                            var item = prop.Value;
                            string actType = item.TryGetProperty("actType", out var at) ? at.GetString() ?? "" : "";
                            string rawName = item.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                            string id = prop.Name;

                            // Handle canonical Main Theme Chapters: main_0, main_1, ..., main_15
                            if (actType == "MAIN_STORY" || id.StartsWith("main_", StringComparison.OrdinalIgnoreCase))
                            {
                                var mainEps = new List<StoryEpisodeInfo>();
                                if (item.TryGetProperty("infoUnlockDatas", out var mainDatas) && mainDatas.ValueKind == JsonValueKind.Array)
                                {
                                    int epIdx = 1;
                                    foreach (var epElem in mainDatas.EnumerateArray())
                                    {
                                        string storyId = epElem.TryGetProperty("storyId", out var sId) ? sId.GetString() ?? "" : "";
                                        string storyCode = epElem.TryGetProperty("storyCode", out var sCode) ? sCode.GetString() ?? "" : "";
                                        string storyName = epElem.TryGetProperty("storyName", out var sName) ? sName.GetString() ?? "" : "";
                                        string storyTxt = epElem.TryGetProperty("storyTxt", out var sTxt) ? sTxt.GetString() ?? "" : "";
                                        string avgTag = epElem.TryGetProperty("avgTag", out var aTag) ? aTag.GetString() ?? "" : "";

                                        // Localize episode info if EN has it
                                        if (enEpisodes.TryGetValue(storyTxt, out var enEp))
                                        {
                                            if (!string.IsNullOrWhiteSpace(enEp.Code) && !ContainsChinese(enEp.Code)) storyCode = enEp.Code;
                                            if (!string.IsNullOrWhiteSpace(enEp.Name) && !ContainsChinese(enEp.Name)) storyName = enEp.Name;
                                            if (!string.IsNullOrWhiteSpace(enEp.AvgTag) && !ContainsChinese(enEp.AvgTag)) avgTag = enEp.AvgTag;
                                        }
                                        else if (KnownEpisodeTranslations.TryGetValue(storyTxt, out var knownEpName))
                                        {
                                            storyName = knownEpName;
                                        }

                                        // Strictly sanitize any remaining Chinese strings
                                        if (ContainsChinese(storyName) || string.IsNullOrWhiteSpace(storyName))
                                        {
                                            storyName = KnownEpisodeTranslations.TryGetValue(storyTxt, out var trEp) ? trEp : $"Operation {(string.IsNullOrWhiteSpace(storyCode) ? $"{epIdx}" : storyCode)}";
                                        }

                                        if (ContainsChinese(storyCode))
                                        {
                                            storyCode = "";
                                        }

                                        // Determine tactical avg tag if not provided in JSON or Chinese
                                        if (ContainsChinese(avgTag) || string.IsNullOrWhiteSpace(avgTag))
                                        {
                                            if (storyTxt.EndsWith("_beg", StringComparison.OrdinalIgnoreCase))
                                                avgTag = "Before Operation";
                                            else if (storyTxt.EndsWith("_end", StringComparison.OrdinalIgnoreCase))
                                                avgTag = "After Operation";
                                            else if (storyTxt.Contains("_st", StringComparison.OrdinalIgnoreCase) || storyTxt.Contains("guide", StringComparison.OrdinalIgnoreCase))
                                                avgTag = "Story Interlude";
                                            else
                                                avgTag = "Story Node";
                                        }

                                        if (string.IsNullOrWhiteSpace(storyCode))
                                        {
                                            if (storyTxt.Contains("guide", StringComparison.OrdinalIgnoreCase))
                                                storyCode = $"0-0{(epIdx == 1 ? "A" : "B")}";
                                            else
                                                storyCode = $"ST-{epIdx}";
                                        }

                                        if (!string.IsNullOrWhiteSpace(storyTxt))
                                        {
                                            mainEps.Add(new StoryEpisodeInfo
                                            {
                                                StoryId = string.IsNullOrEmpty(storyId) ? $"{id}_{epIdx}" : storyId,
                                                StoryCode = storyCode,
                                                StoryName = storyName,
                                                StoryPath = storyTxt,
                                                AvgTag = avgTag
                                            });
                                            epIdx++;
                                        }
                                    }
                                }

                                if (mainEps.Count > 0)
                                {
                                    _cachedMainChapterEpisodes[id] = mainEps;
                                }
                                continue;
                            }

                            if (actType != "ACTIVITY_STORY" && actType != "MINI_STORY")
                                continue;

                            // Determine localized title
                            string name = rawName;
                            string subtitle = actType == "MINI_STORY" ? "Confidential Personnel Vignette" : "Intermezzi & Canon Expedition";

                            if (enEventNames.TryGetValue(id, out var enName) && !string.IsNullOrWhiteSpace(enName) && !ContainsChinese(enName))
                            {
                                name = enName;
                            }
                            else if (KnownEventTranslations.TryGetValue(id, out var tr))
                            {
                                name = tr.EnTitle;
                                subtitle = tr.EnSubtitle;
                            }
                            else if (ContainsChinese(name))
                            {
                                if (id.StartsWith("act", StringComparison.OrdinalIgnoreCase) && id.EndsWith("mini", StringComparison.OrdinalIgnoreCase))
                                {
                                    name = $"Public Affairs Record #{id.Replace("act", "", StringComparison.OrdinalIgnoreCase).Replace("mini", "", StringComparison.OrdinalIgnoreCase)}";
                                }
                                else if (id.StartsWith("act", StringComparison.OrdinalIgnoreCase) && id.EndsWith("side", StringComparison.OrdinalIgnoreCase))
                                {
                                    name = $"Special Operation #{id.Replace("act", "", StringComparison.OrdinalIgnoreCase).Replace("side", "", StringComparison.OrdinalIgnoreCase)}";
                                }
                                else
                                {
                                    name = $"Operation {id.ToUpperInvariant()}";
                                }
                            }

                            var episodes = new List<StoryEpisodeInfo>();
                            if (item.TryGetProperty("infoUnlockDatas", out var datas) && datas.ValueKind == JsonValueKind.Array)
                            {
                                int epIdx = 1;
                                foreach (var epElem in datas.EnumerateArray())
                                {
                                    string storyId = epElem.TryGetProperty("storyId", out var sId) ? sId.GetString() ?? "" : "";
                                    string storyCode = epElem.TryGetProperty("storyCode", out var sCode) ? sCode.GetString() ?? "" : "";
                                    string storyName = epElem.TryGetProperty("storyName", out var sName) ? sName.GetString() ?? "" : "";
                                    string storyTxt = epElem.TryGetProperty("storyTxt", out var sTxt) ? sTxt.GetString() ?? "" : "";

                                    // Localize episode info if EN has it
                                    if (enEpisodes.TryGetValue(storyTxt, out var enEp))
                                    {
                                        if (!string.IsNullOrWhiteSpace(enEp.Code) && !ContainsChinese(enEp.Code)) storyCode = enEp.Code;
                                        if (!string.IsNullOrWhiteSpace(enEp.Name) && !ContainsChinese(enEp.Name)) storyName = enEp.Name;
                                    }
                                    else if (KnownEpisodeTranslations.TryGetValue(storyTxt, out var knownEpName))
                                    {
                                        storyName = knownEpName;
                                    }

                                    // Strictly sanitize any remaining Chinese strings
                                    if (ContainsChinese(storyName) || string.IsNullOrWhiteSpace(storyName))
                                    {
                                        storyName = KnownEpisodeTranslations.TryGetValue(storyTxt, out var trEp) ? trEp : $"Operation {(string.IsNullOrWhiteSpace(storyCode) ? $"ST-{epIdx}" : storyCode)}";
                                    }

                                    if (ContainsChinese(storyCode) || string.IsNullOrWhiteSpace(storyCode))
                                    {
                                        storyCode = $"ST-{epIdx}";
                                    }

                                    // Determine tactical avg tag (Before / After Operation / Interlude)
                                    string avgTag = "";
                                    if (storyTxt.EndsWith("_beg", StringComparison.OrdinalIgnoreCase))
                                        avgTag = "Before Operation";
                                    else if (storyTxt.EndsWith("_end", StringComparison.OrdinalIgnoreCase))
                                        avgTag = "After Operation";
                                    else if (storyTxt.Contains("_st", StringComparison.OrdinalIgnoreCase))
                                        avgTag = "Story Interlude";

                                    if (!string.IsNullOrWhiteSpace(storyTxt))
                                    {
                                        episodes.Add(new StoryEpisodeInfo
                                        {
                                            StoryId = string.IsNullOrEmpty(storyId) ? $"{id}_{epIdx}" : storyId,
                                            StoryCode = storyCode,
                                            StoryName = string.IsNullOrEmpty(storyName) ? $"Episode {epIdx}" : storyName,
                                            StoryPath = storyTxt,
                                            AvgTag = avgTag
                                        });
                                        epIdx++;
                                    }
                                }
                            }

                            if (episodes.Count == 0)
                                continue;

                            var node = new StoryNode
                            {
                                Id = id,
                                Code = actType == "MINI_STORY" ? "PUBLIC AFFAIRS" : "SPECIAL OPERATION",
                                Title = name,
                                SubTitle = subtitle,
                                Description = actType == "MINI_STORY"
                                    ? $"Rhodes Island archival vignette and personal memoir ({name}) with {episodes.Count} canon episodes."
                                    : $"Major tactical operation and military campaign recorded in Arknights archives ({name}) with {episodes.Count} story stages.",
                                NodeType = actType == "MINI_STORY" ? StoryNodeType.StoryCollection : StoryNodeType.SideStory,
                                BannerUrl = GetEventBannerUrl(id),
                                YouTubePvId = EventYouTubePvMap.TryGetValue(id, out var pv) ? pv : null,
                                Episodes = episodes
                            };

                            if (actType == "MINI_STORY")
                            {
                                publicAffairs.Add(node);
                            }
                            else
                            {
                                specialOps.Add(node);
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(ex, "[Story Parser] Error parsing story_review_table.json");
                    }
                }

                if (specialOps.Count > 0)
                {
                    try
                    {
                        if (!Directory.Exists(StoryCacheDir))
                        {
                            Directory.CreateDirectory(StoryCacheDir);
                        }
                        var payload = new StoryReviewCachePayload
                        {
                            SpecialOps = specialOps,
                            PublicAffairs = publicAffairs,
                            MainChapterEpisodes = new Dictionary<string, List<StoryEpisodeInfo>>(_cachedMainChapterEpisodes, StringComparer.OrdinalIgnoreCase)
                        };
                        var jsonToSave = JsonSerializer.Serialize(payload, cacheJsonOpts);
                        await File.WriteAllTextAsync(parsedCacheFile, jsonToSave, System.Text.Encoding.UTF8);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogDebug(ex, "[Story Review Cache] Failed to save parsed story review cache to disk.");
                    }
                }
                else
                {
                    // Fallback to stale disk cache if network was unreachable, otherwise curated events
                    if (File.Exists(parsedCacheFile))
                    {
                        try
                        {
                            var staleJson = await File.ReadAllTextAsync(parsedCacheFile, System.Text.Encoding.UTF8);
                            var stalePayload = JsonSerializer.Deserialize<StoryReviewCachePayload>(staleJson, cacheJsonOpts);
                            if (stalePayload != null && stalePayload.SpecialOps.Count > 0)
                            {
                                specialOps = stalePayload.SpecialOps;
                                publicAffairs = stalePayload.PublicAffairs ?? [];
                                if (stalePayload.MainChapterEpisodes != null)
                                {
                                    foreach (var kvp in stalePayload.MainChapterEpisodes)
                                    {
                                        _cachedMainChapterEpisodes[kvp.Key] = kvp.Value;
                                    }
                                }
                            }
                        }
                        catch { }
                    }

                    if (specialOps.Count == 0)
                    {
                        specialOps = BuildBaselineSpecialOps();
                    }
                    if (publicAffairs.Count == 0)
                    {
                        publicAffairs = BuildBaselinePublicAffairs();
                    }
                }

                // Merge baseline catalog to ensure no canonical event is ever missing even if network tables were partial
                var baselineOps = BuildBaselineSpecialOps();
                var opIdSet = new HashSet<string>(specialOps.Select(s => s.Id), StringComparer.OrdinalIgnoreCase);
                foreach (var b in baselineOps)
                {
                    if (!opIdSet.Contains(b.Id))
                    {
                        specialOps.Add(b);
                        opIdSet.Add(b.Id);
                    }
                }

                var baselinePas = BuildBaselinePublicAffairs();
                var paIdSet = new HashSet<string>(publicAffairs.Select(p => p.Id), StringComparer.OrdinalIgnoreCase);
                foreach (var p in baselinePas)
                {
                    if (!paIdSet.Contains(p.Id))
                    {
                        publicAffairs.Add(p);
                        paIdSet.Add(p.Id);
                    }
                }

                _cachedPublicAffairs = publicAffairs;
                _cachedSpecialOps = specialOps;

                _logger.LogInformation("[Story Review] Successfully loaded {SpecialCount} Special Operations and {PublicCount} Public Affairs vignettes from official archives.",
                    _cachedSpecialOps.Count, _cachedPublicAffairs.Count);

                return (_cachedSpecialOps, _cachedPublicAffairs);
            }
            finally
            {
                _storyReviewLock.Release();
            }
        }

        private static List<StoryNode> BuildBaselineSpecialOps()
        {
            return
            [
                new StoryNode { Id = "1stact", Code = "SIDE STORY", Title = "Grani and the Knights' Treasure", SubTitle = "The Treasure of Kazimierz", Description = "Grani and Skadi search for a legendary Kazimierz knight's treasure in a remote village.", NodeType = StoryNodeType.SideStory, BannerUrl = GetEventBannerUrl("1stact"), YouTubePvId = "jfBBEoJ_e4A", Episodes = [new StoryEpisodeInfo { StoryId = "gt_1", StoryCode = "GT-1", StoryName = "Treasure Hunt", StoryPath = "activities/1stact/level_1stact_01" }] },
                new StoryNode { Id = "act3d0", Code = "SIDE STORY", Title = "Heart of Surging Flame", SubTitle = "Siesta Obsidian Music Festival", Description = "Rhodes Island operators visit the volcanic resort city of Siesta during its world-famous music festival.", NodeType = StoryNodeType.SideStory, BannerUrl = GetEventBannerUrl("act3d0"), YouTubePvId = "jfBBEoJ_e4A", Episodes = [new StoryEpisodeInfo { StoryId = "of_1", StoryCode = "OF-1", StoryName = "Siesta Arrival", StoryPath = "activities/act3d0/level_act3d0_01" }] },
                new StoryNode { Id = "act5d0", Code = "SIDE STORY", Title = "Code of Brawl", SubTitle = "Penguin Logistics Gang War", Description = "A chaotic night between the Lungmen Mafia families and Emperor's Penguin Logistics.", NodeType = StoryNodeType.SideStory, BannerUrl = GetEventBannerUrl("act5d0"), YouTubePvId = "jfBBEoJ_e4A", Episodes = [new StoryEpisodeInfo { StoryId = "cb_1", StoryCode = "CB-1", StoryName = "Midnight Delivery", StoryPath = "activities/act5d0/level_act5d0_01" }] },
                new StoryNode { Id = "act6d5", Code = "SIDE STORY", Title = "Ancient Forge", SubTitle = "The Tale of the Yan Blacksmith", Description = "Nian introduces the Doctor to an ancient blacksmith film shoot in the outskirts of Lungmen.", NodeType = StoryNodeType.SideStory, BannerUrl = GetEventBannerUrl("act6d5"), YouTubePvId = "jfBBEoJ_e4A", Episodes = [new StoryEpisodeInfo { StoryId = "af_1", StoryCode = "AF-1", StoryName = "The Script", StoryPath = "activities/act6d5/level_act6d5_01" }] },
                new StoryNode { Id = "act9d0", Code = "INTERLUDE", Title = "Darknights Memoir", SubTitle = "Babel & The Mercenary's Past", Description = "The past of W, Ines, Hoederer, and the fall of Queen Theresa aboard the landship Babel.", NodeType = StoryNodeType.Intermezzi, BannerUrl = GetEventBannerUrl("act9d0"), YouTubePvId = "s_6iLn-my9I", Episodes = [new StoryEpisodeInfo { StoryId = "dm_1", StoryCode = "DM-1", StoryName = "Nameless Mercenaries", StoryPath = "activities/act9d0/level_act9d0_01" }] },
                new StoryNode { Id = "act11d0", Code = "SIDE STORY", Title = "Twilight of Wolumonde", SubTitle = "The Fire of the Catastrophe", Description = "A mysterious tragedy burns through the Leithanien city of Wolumonde.", NodeType = StoryNodeType.SideStory, BannerUrl = GetEventBannerUrl("act11d0"), YouTubePvId = "jfBBEoJ_e4A", Episodes = [new StoryEpisodeInfo { StoryId = "tw_1", StoryCode = "TW-1", StoryName = "Wolumonde Ashes", StoryPath = "activities/act11d0/level_act11d0_01" }] },
                new StoryNode { Id = "act12d0", Code = "SIDE STORY", Title = "The Great Chief Returns", SubTitle = "The Jungles of Sargon", Description = "Gavial, Eunectes, and Tomimi settle ancient tribal scores deep in the Acahualla rainforest.", NodeType = StoryNodeType.SideStory, BannerUrl = GetEventBannerUrl("act12d0"), YouTubePvId = "jfBBEoJ_e4A", Episodes = [new StoryEpisodeInfo { StoryId = "ri_1", StoryCode = "RI-1", StoryName = "Jungle Chief", StoryPath = "activities/act12d0/level_act12d0_01" }] },
                new StoryNode { Id = "act13d5", Code = "SIDE STORY", Title = "Maria Nearl", SubTitle = "The Kazimierz Major", Description = "Maria Nearl fights in the knight arena to defend the honor of the Nearl family.", NodeType = StoryNodeType.SideStory, BannerUrl = GetEventBannerUrl("act13d5"), YouTubePvId = "m0k6w28q-Sg", Episodes = [new StoryEpisodeInfo { StoryId = "mn_1", StoryCode = "MN-1", StoryName = "The First Bout", StoryPath = "activities/act13d5/level_act13d5_01" }] },
                new StoryNode { Id = "act15d0", Code = "SIDE STORY", Title = "Mansfield Break", SubTitle = "Escape from Mansfield State Prison", Description = "Anthony (Mountain) and Robin orchestrate a daring escape from Mansfield State Prison.", NodeType = StoryNodeType.SideStory, BannerUrl = GetEventBannerUrl("act15d0"), YouTubePvId = "7wDQi0jykwA", Episodes = [new StoryEpisodeInfo { StoryId = "mb_1", StoryCode = "MB-1", StoryName = "Prison Break", StoryPath = "activities/act15d0/level_act15d0_01" }] },
                new StoryNode { Id = "act17d0", Code = "COLLABORATION", Title = "Operation Originium Dust", SubTitle = "Team Rainbow Crosses to Terra", Description = "Team Rainbow (Ash, Tachanka, Blitz, Frost) are thrust into the harsh reality of Terra.", NodeType = StoryNodeType.SideStory, BannerUrl = GetEventBannerUrl("act17d0"), YouTubePvId = "jfBBEoJ_e4A", Episodes = [new StoryEpisodeInfo { StoryId = "od_1", StoryCode = "OD-1", StoryName = "Crossed Borders", StoryPath = "activities/act17d0/level_act17d0_01" }] },
                new StoryNode { Id = "act18d0", Code = "INTERLUDE", Title = "A Walk in the Dust", SubTitle = "Kal'tsit's Century-Long Odyssey", Description = "Kal'tsit's centuries-spanning journey across the nations of Terra.", NodeType = StoryNodeType.Intermezzi, BannerUrl = GetEventBannerUrl("act18d0"), YouTubePvId = "7Xo9qR33b-s", Episodes = [new StoryEpisodeInfo { StoryId = "wd_1", StoryCode = "WD-1", StoryName = "The Wanderer", StoryPath = "activities/act18d0/level_act18d0_01" }] },
                new StoryNode { Id = "act18d3", Code = "SIDE STORY", Title = "Under Tides", SubTitle = "The Abyssal Call", Description = "Gladiia and Specter journey to an Iberian coastal town to confront the emerging Seaborn swarm.", NodeType = StoryNodeType.SideStory, BannerUrl = GetEventBannerUrl("act18d3"), YouTubePvId = "lxNAnlS2jLs", Episodes = [new StoryEpisodeInfo { StoryId = "ut_1", StoryCode = "SV-1", StoryName = "The Mist", StoryPath = "activities/act18d3/level_act18d3_01" }] },
                new StoryNode { Id = "act12side", Code = "SIDE STORY", Title = "Dossoles Holiday", SubTitle = "The Resort of Intrigue", Description = "Ch'en leaves Lungmen to investigate the opulent resort city of Dossoles in Bolivar.", NodeType = StoryNodeType.SideStory, BannerUrl = GetEventBannerUrl("act12side"), YouTubePvId = "jfBBEoJ_e4A", Episodes = [new StoryEpisodeInfo { StoryId = "dh_1", StoryCode = "DH-1", StoryName = "Tropical Heat", StoryPath = "activities/act12side/level_act12side_01" }] },
                new StoryNode { Id = "act20side", Code = "SIDE STORY", Title = "Near Light", SubTitle = "The Radiant Knight Returns", Description = "Margaret Nearl returns to the Kazimierz Major arena to ignite a beacon of true chivalry.", NodeType = StoryNodeType.SideStory, BannerUrl = GetEventBannerUrl("act20side"), YouTubePvId = "7qS2N8P-OMQ", Episodes = [new StoryEpisodeInfo { StoryId = "nl_1", StoryCode = "NL-1", StoryName = "Knight's Arena", StoryPath = "activities/act20side/level_act20side_01" }] },
                new StoryNode { Id = "act14side", Code = "SIDE STORY", Title = "Break the Ice", SubTitle = "The Cold Peak of Kjerag", Description = "SilverAsh and Karlan Commercial launch a political maneuver to unite the snowy realm of Kjerag.", NodeType = StoryNodeType.SideStory, BannerUrl = GetEventBannerUrl("act14side"), YouTubePvId = "5vX7k3R6j4A", Episodes = [new StoryEpisodeInfo { StoryId = "bi_1", StoryCode = "BI-1", StoryName = "Snow Peak", StoryPath = "activities/act14side/level_act14side_01" }] },
                new StoryNode { Id = "act15side", Code = "SIDE STORY", Title = "Who is Real", SubTitle = "The Painted Realm of Dusk", Description = "Lava and Kroos search for the mysterious painter Dusk inside a surreal ink painting world.", NodeType = StoryNodeType.SideStory, BannerUrl = GetEventBannerUrl("act15side"), YouTubePvId = "jfBBEoJ_e4A", Episodes = [new StoryEpisodeInfo { StoryId = "wr_1", StoryCode = "WR-1", StoryName = "Ink World", StoryPath = "activities/act15side/level_act15side_01" }] },
                new StoryNode { Id = "act16side", Code = "SIDE STORY", Title = "Guiding Ahead", SubTitle = "The Notarial Apparatus of Laterano", Description = "Fiammetta, Mostima, and Andoain clash over the fate of Laterano and the Holy City.", NodeType = StoryNodeType.SideStory, BannerUrl = GetEventBannerUrl("act16side"), YouTubePvId = "eB4l0U6d8rI", Episodes = [new StoryEpisodeInfo { StoryId = "ga_1", StoryCode = "GA-1", StoryName = "Holy City", StoryPath = "activities/act16side/level_act16side_01" }] },
                new StoryNode { Id = "act17side", Code = "SIDE STORY", Title = "Stultifera Navis", SubTitle = "The Golden Age Will Return Again", Description = "Specter, Irene, and Gladiia search for the lost flagship Stultifera Navis in Iberia.", NodeType = StoryNodeType.SideStory, BannerUrl = GetEventBannerUrl("act17side"), YouTubePvId = "1EhnnOeuSeE", Episodes = [new StoryEpisodeInfo { StoryId = "sn_1", StoryCode = "SN-1", StoryName = "Dreadnought Wake", StoryPath = "activities/act17side/level_act17side_01" }] },
                new StoryNode { Id = "act18side", Code = "SIDE STORY", Title = "Lingering Echoes", SubTitle = "The Witch King's Sonata", Description = "Ebenholz and Czerny confront the cursed musical legacy of the Witch King in Leithanien.", NodeType = StoryNodeType.SideStory, BannerUrl = GetEventBannerUrl("act18side"), YouTubePvId = "7M2K684E-d8", Episodes = [new StoryEpisodeInfo { StoryId = "le_1", StoryCode = "LE-1", StoryName = "Discordant Notes", StoryPath = "activities/act18side/level_act18side_01" }] },
                new StoryNode { Id = "act19side", Code = "SIDE STORY", Title = "Dorothy's Vision", SubTitle = "The Rhine Lab Transmitter Experiment", Description = "Dorothy Moore creates a neural collective transmitter at Rhine Lab Site 356.", NodeType = StoryNodeType.SideStory, BannerUrl = GetEventBannerUrl("act19side"), YouTubePvId = "Ud0JUffpWSs", Episodes = [new StoryEpisodeInfo { StoryId = "dv_1", StoryCode = "DV-1", StoryName = "Neural Link", StoryPath = "activities/act19side/level_act19side_01" }] },
                new StoryNode { Id = "act21side", Code = "SIDE STORY", Title = "What the Firelight Casts", SubTitle = "Flames of the Tara Uprising", Description = "Reed and the Dublinn rebellion fight for the emancipation of the Tara people.", NodeType = StoryNodeType.SideStory, BannerUrl = GetEventBannerUrl("act21side"), YouTubePvId = "jfBBEoJ_e4A", Episodes = [new StoryEpisodeInfo { StoryId = "fc_1", StoryCode = "FC-1", StoryName = "Shadow of Tara", StoryPath = "activities/act21side/level_act21side_01" }] },
                new StoryNode { Id = "act22side", Code = "SIDE STORY", Title = "Invitation to Wine", SubTitle = "The Poetry of Shangshu", Description = "Ling, Lee, and Blacknight investigate mysterious divine beast anomalies in Shangshu.", NodeType = StoryNodeType.SideStory, BannerUrl = GetEventBannerUrl("act22side"), YouTubePvId = "jfBBEoJ_e4A", Episodes = [new StoryEpisodeInfo { StoryId = "iw_1", StoryCode = "IW-1", StoryName = "Wine Poem", StoryPath = "activities/act22side/level_act22side_01" }] },
                new StoryNode { Id = "act23side", Code = "SIDE STORY", Title = "Where Vernal Winds Will Never Blow", SubTitle = "The Martial Grandeur of Yumen", Description = "Chongyue and the martial arts masters of Yumen defend the nomadic fortress from ancient forces.", NodeType = StoryNodeType.SideStory, BannerUrl = GetEventBannerUrl("act23side"), YouTubePvId = "jfBBEoJ_e4A", Episodes = [new StoryEpisodeInfo { StoryId = "wb_1", StoryCode = "WB-1", StoryName = "Yumen Gate", StoryPath = "activities/act23side/level_act23side_01" }] },
                new StoryNode { Id = "act24side", Code = "COLLABORATION", Title = "A Flurry to the Flame", SubTitle = "Monster Hunter x Arknights", Description = "Yato and Noir Corne don Rathalos and Kirin armor to battle wyverns in Sargon.", NodeType = StoryNodeType.SideStory, BannerUrl = GetEventBannerUrl("act24side"), YouTubePvId = "jfBBEoJ_e4A", Episodes = [new StoryEpisodeInfo { StoryId = "mh_1", StoryCode = "CF-1", StoryName = "Wyvern Trail", StoryPath = "activities/act24side/level_act24side_01" }] },
                new StoryNode { Id = "act25side", Code = "SIDE STORY", Title = "Lone Trail", SubTitle = "Columbia Space Program", Description = "Kristen Wright pierces Terra's false sky to reach the cosmic frontier.", NodeType = StoryNodeType.SideStory, BannerUrl = GetEventBannerUrl("act25side"), YouTubePvId = "SIFJorEsyyw", Episodes = [new StoryEpisodeInfo { StoryId = "cw_1", StoryCode = "CW-1", StoryName = "First Flight", StoryPath = "activities/act25side/level_act25side_01" }] },
                new StoryNode { Id = "act26side", Code = "SIDE STORY", Title = "Hortus de Escapismo", SubTitle = "The Garden of Sanctuary", Description = "Federico the Exequias investigates an isolated Lateran monastery harboring Sarkaz refugees.", NodeType = StoryNodeType.SideStory, BannerUrl = GetEventBannerUrl("act26side"), YouTubePvId = "jfBBEoJ_e4A", Episodes = [new StoryEpisodeInfo { StoryId = "he_1", StoryCode = "HE-1", StoryName = "Sanctuary", StoryPath = "activities/act26side/level_act26side_01" }] },
                new StoryNode { Id = "act27side", Code = "SIDE STORY", Title = "So Long, Adele", SubTitle = "The Gentle Sheep and the Hot Spring", Description = "Eyjafjalla researches volcanic clouds and uncovers musical echoes in Siesta.", NodeType = StoryNodeType.SideStory, BannerUrl = GetEventBannerUrl("act27side"), YouTubePvId = "bT_Z8d30rPQ", Episodes = [new StoryEpisodeInfo { StoryId = "sl_1", StoryCode = "SL-1", StoryName = "Summer Breeze", StoryPath = "activities/act27side/level_act27side_01" }] },
                new StoryNode { Id = "act28side", Code = "SIDE STORY", Title = "Il Siracusano", SubTitle = "The Wolf and The Mafia", Description = "Texas returns to Siracusa to confront the twelve Mafia families and her past.", NodeType = StoryNodeType.SideStory, BannerUrl = GetEventBannerUrl("act28side"), YouTubePvId = "OKNlnmqGd9A", Episodes = [new StoryEpisodeInfo { StoryId = "is_1", StoryCode = "IS-1", StoryName = "Famiglia", StoryPath = "activities/act28side/level_act28side_01" }] },
                new StoryNode { Id = "act29side", Code = "SIDE STORY", Title = "Zwillingstürme im Herbst", SubTitle = "The Spire of Twilight & The Empress", Description = "In Leithanien, the twin spires resound with the lingering voice of the Witch King.", NodeType = StoryNodeType.SideStory, BannerUrl = GetEventBannerUrl("act29side"), YouTubePvId = "tL6_n1sK368", Episodes = [new StoryEpisodeInfo { StoryId = "zt_1", StoryCode = "ZT-1", StoryName = "Autumn Sonata", StoryPath = "activities/act29side/level_act29side_01" }] },
                new StoryNode { Id = "act30side", Code = "SIDE STORY", Title = "The Rides to Lake Silberneherze", SubTitle = "The Great Silverfrost Expedition", Description = "Degenbrecher and the Karlan Commercial expedition explore the forbidden holy peaks of Kjerag.", NodeType = StoryNodeType.SideStory, BannerUrl = GetEventBannerUrl("act30side"), YouTubePvId = "Q0jR1xK24gM", Episodes = [new StoryEpisodeInfo { StoryId = "rs_1", StoryCode = "RS-1", StoryName = "Frozen Trail", StoryPath = "activities/act30side/level_act30side_01" }] },
                new StoryNode { Id = "act31side", Code = "SIDE STORY", Title = "Here A People Sows", SubTitle = "The Harvest of Great Yan", Description = "Shu and the farmers of Dahuang harvest grain while warding off primordial Catastrophes.", NodeType = StoryNodeType.SideStory, BannerUrl = GetEventBannerUrl("act31side"), YouTubePvId = "J1d2kF8pLmQ", Episodes = [new StoryEpisodeInfo { StoryId = "hs_1", StoryCode = "HS-1", StoryName = "Grain Field", StoryPath = "activities/act31side/level_act31side_01" }] },
                new StoryNode { Id = "act33side", Code = "COLLABORATION", Title = "Operation Lucent Arrowhead", SubTitle = "Rainbow Six Siege x Arknights II", Description = "Ela, Doc, and Iana investigate an underground Originium mine in Columbia.", NodeType = StoryNodeType.SideStory, BannerUrl = GetEventBannerUrl("act33side"), YouTubePvId = "jfBBEoJ_e4A", Episodes = [new StoryEpisodeInfo { StoryId = "la_1", StoryCode = "OL-1", StoryName = "Arrowhead Breach", StoryPath = "activities/act33side/level_act33side_01" }] },
                new StoryNode { Id = "act34side", Code = "INTERLUDE", Title = "Babel", SubTitle = "Origin of the Doctor & The Crown", Description = "The genesis of Babel, Queen Theresa's sanctuary, and the Doctor's pre-amnesia past.", NodeType = StoryNodeType.Intermezzi, BannerUrl = GetEventBannerUrl("act34side"), YouTubePvId = "ptTcDSQF8nw", Episodes = [new StoryEpisodeInfo { StoryId = "bb_1", StoryCode = "BB-1", StoryName = "The Black Crown", StoryPath = "activities/act34side/level_act34side_01" }] },
                new StoryNode { Id = "act38side", Code = "SIDE STORY", Title = "I Portatori delle Tempeste", SubTitle = "The Storm Bearers of Siracusa", Description = "Lappland the Decadenza wanders through the wilderness as wolves howl in Siracusa.", NodeType = StoryNodeType.SideStory, BannerUrl = GetEventBannerUrl("act38side"), YouTubePvId = "jfBBEoJ_e4A", Episodes = [new StoryEpisodeInfo { StoryId = "st_1", StoryCode = "ST-1", StoryName = "The Storm", StoryPath = "activities/act38side/level_act38side_01" }] },
                new StoryNode { Id = "act39side", Code = "SIDE STORY", Title = "In the Name of Pale Sea", SubTitle = "Path of Life in Abyssal Waters", Description = "Ulpianus and the Abyssal Hunters delve into the cradle of the Seaborn to forge a future.", NodeType = StoryNodeType.SideStory, BannerUrl = GetEventBannerUrl("act39side"), YouTubePvId = "jfBBEoJ_e4A", Episodes = [new StoryEpisodeInfo { StoryId = "ps_1", StoryCode = "PS-1", StoryName = "Pale Waters", StoryPath = "activities/act39side/level_act39side_01" }] },
                new StoryNode { Id = "act40side", Code = "SIDE STORY", Title = "Joy of Our Reunion", SubTitle = "The Grand Gathering of the Siblings", Description = "The Sui siblings assemble in Great Yan for an epoch-defining reunion.", NodeType = StoryNodeType.SideStory, BannerUrl = GetEventBannerUrl("act40side"), YouTubePvId = "jfBBEoJ_e4A", Episodes = [new StoryEpisodeInfo { StoryId = "jr_1", StoryCode = "JR-1", StoryName = "Reunion Gate", StoryPath = "activities/act40side/level_act40side_01" }] },
                new StoryNode { Id = "act47side", Code = "SIDE STORY", Title = "Unrealized Realities", SubTitle = "The Alternate Timelines of Rhine Lab", Description = "Simulated realities and memory fragments from the deepest laboratories of Rhine Lab.", NodeType = StoryNodeType.SideStory, BannerUrl = GetEventBannerUrl("act47side"), YouTubePvId = "Hm1A6zLlmbk", Episodes = [new StoryEpisodeInfo { StoryId = "ur_1", StoryCode = "UR-1", StoryName = "Virtual Lab", StoryPath = "activities/act47side/level_act47side_01" }] },
                new StoryNode { Id = "act51side", Code = "SIDE STORY", Title = "People, A People", SubTitle = "The Resilience of the Common Folk", Description = "The struggles, perseverance, and quiet heroism of the everyday people across Terra.", NodeType = StoryNodeType.SideStory, BannerUrl = GetEventBannerUrl("act51side"), YouTubePvId = "HfuqfIbl30g", Episodes = [new StoryEpisodeInfo { StoryId = "pp_1", StoryCode = "PP-1", StoryName = "We The People", StoryPath = "activities/act51side/level_act51side_01" }] }
            ];
        }

        private static List<StoryNode> BuildBaselinePublicAffairs()
        {
            return
            [
                new StoryNode { Id = "act4d0", Code = "STORY COLLECTION", Title = "Operational Intelligence", SubTitle = "Rhodes Island Field Operations", Description = "Vignettes highlighting the covert intelligence operations of Rhodes Island squads.", NodeType = StoryNodeType.StoryCollection, BannerUrl = GetEventBannerUrl("act4d0"), YouTubePvId = "jfBBEoJ_e4A", Episodes = [new StoryEpisodeInfo { StoryId = "oi_1", StoryCode = "OI-1", StoryName = "Anonymous Transmission", StoryPath = "activities/act4d0/level_act4d0_01" }] },
                new StoryNode { Id = "act7d5", Code = "STORY COLLECTION", Title = "Stories of Afternoon", SubTitle = "Quiet Moments on the Landship", Description = "Peaceful afternoons and lighthearted encounters among the operators of Rhodes Island.", NodeType = StoryNodeType.StoryCollection, BannerUrl = GetEventBannerUrl("act7d5"), YouTubePvId = "jfBBEoJ_e4A", Episodes = [new StoryEpisodeInfo { StoryId = "sa_1", StoryCode = "SA-1", StoryName = "Warm Tea", StoryPath = "activities/act7d5/level_act7d5_01" }] },
                new StoryNode { Id = "act10d5", Code = "STORY COLLECTION", Title = "Children of Ursus", SubTitle = "Nightmare at Peterheim High", Description = "Haunting memories sealed inside Peterheim Middle School among the Ursus student council.", NodeType = StoryNodeType.StoryCollection, BannerUrl = GetEventBannerUrl("act10d5"), YouTubePvId = "em2_QcEDOn8", Episodes = [new StoryEpisodeInfo { StoryId = "cu_1", StoryCode = "SV-1", StoryName = "White Flower", StoryPath = "activities/act10d5/level_act10d5_01" }] },
                new StoryNode { Id = "act14d0", Code = "STORY COLLECTION", Title = "Rewinding Breeze", SubTitle = "Memories Across Terra", Description = "Short stories following Phantom, Surtr, Meteorite, and Arene across different lands.", NodeType = StoryNodeType.StoryCollection, BannerUrl = GetEventBannerUrl("act14d0"), YouTubePvId = "jfBBEoJ_e4A", Episodes = [new StoryEpisodeInfo { StoryId = "rb_1", StoryCode = "RB-1", StoryName = "Wandering Breeze", StoryPath = "activities/act14d0/level_act14d0_01" }] },
                new StoryNode { Id = "act16d5", Code = "STORY COLLECTION", Title = "Beyond Here", SubTitle = "Personnel Dossiers & Horizons", Description = "Chronicles documenting Archetto, Iris, Blemishine, and Silence.", NodeType = StoryNodeType.StoryCollection, BannerUrl = GetEventBannerUrl("act16d5"), YouTubePvId = "jfBBEoJ_e4A", Episodes = [new StoryEpisodeInfo { StoryId = "bh_1", StoryCode = "BH-1", StoryName = "Monastery Bells", StoryPath = "activities/act16d5/level_act16d5_01" }] },
                new StoryNode { Id = "act9mini", Code = "STORY COLLECTION", Title = "Pinus Sylvestris", SubTitle = "The Knightly Dream of the Forest", Description = "The rise of the Pinus Sylvestris knight squad (Fartooth, Ashlock, Wild Mane, Justyna).", NodeType = StoryNodeType.StoryCollection, BannerUrl = GetEventBannerUrl("act9mini"), YouTubePvId = "eJ5ZJ039w8A", Episodes = [new StoryEpisodeInfo { StoryId = "ps_1", StoryCode = "PS-1", StoryName = "Forest Arrow", StoryPath = "activities/act9mini/level_act9mini_01" }] },
                new StoryNode { Id = "act12mini", Code = "STORY COLLECTION", Title = "An Obscure Wanderer", SubTitle = "Młynar Nearl's Solitary Road", Description = "The solitary travels and quiet burdens of Młynar Nearl outside the glamorous arenas of Kazimierz.", NodeType = StoryNodeType.StoryCollection, BannerUrl = GetEventBannerUrl("act12mini"), YouTubePvId = "jfBBEoJ_e4A", Episodes = [new StoryEpisodeInfo { StoryId = "ow_1", StoryCode = "OW-1", StoryName = "Rainy Street", StoryPath = "activities/act12mini/level_act12mini_01" }] },
                new StoryNode { Id = "act14mini", Code = "STORY COLLECTION", Title = "Vigilo", SubTitle = "The Doctor's Sealed Memories", Description = "Whispers from the past: conversations between the Doctor, Kal'tsit, and Scout before Chernobog.", NodeType = StoryNodeType.StoryCollection, BannerUrl = GetEventBannerUrl("act14mini"), YouTubePvId = "ptTcDSQF8nw", Episodes = [new StoryEpisodeInfo { StoryId = "vg_1", StoryCode = "VG-1", StoryName = "Spes", StoryPath = "activities/act14mini/level_act14mini_01" }] },
                new StoryNode { Id = "act16mini", Code = "COLLABORATION", Title = "It's Been A Long Time", SubTitle = "Luo Xiaohei x Arknights", Description = "The spirit cat Luo Xiaohei wanders into Terra and shares heartwarming moments with Suzuran.", NodeType = StoryNodeType.StoryCollection, BannerUrl = GetEventBannerUrl("act16mini"), YouTubePvId = "jfBBEoJ_e4A", Episodes = [new StoryEpisodeInfo { StoryId = "lxh_1", StoryCode = "LX-1", StoryName = "Forest Spirit", StoryPath = "activities/act16mini/level_act16mini_01" }] },
                new StoryNode { Id = "act17mini", Code = "STORY COLLECTION", Title = "To Be Continued", SubTitle = "Rhodes Island Day to Day", Description = "Unfinished business, unexpected journeys, and daily routine across Rhodes Island departments.", NodeType = StoryNodeType.StoryCollection, BannerUrl = GetEventBannerUrl("act17mini"), YouTubePvId = "jfBBEoJ_e4A", Episodes = [new StoryEpisodeInfo { StoryId = "tbc_1", StoryCode = "TB-1", StoryName = "To Be Continued", StoryPath = "activities/act17mini/level_act17mini_01" }] },
                new StoryNode { Id = "act21mini", Code = "STORY COLLECTION", Title = "Firelight", SubTitle = "Whispers in the Heather", Description = "Personal accounts of Tara fighters before the flames of County Hillock.", NodeType = StoryNodeType.StoryCollection, BannerUrl = GetEventBannerUrl("act21mini"), YouTubePvId = "jfBBEoJ_e4A", Episodes = [new StoryEpisodeInfo { StoryId = "fl_1", StoryCode = "FL-1", StoryName = "Heather", StoryPath = "activities/act21mini/level_act21mini_01" }] },
                new StoryNode { Id = "act23mini", Code = "STORY COLLECTION", Title = "In Memoria", SubTitle = "Echoes of Rhodes Island", Description = "Memorial archives commemorating operators and allies who sacrificed for Rhodes Island.", NodeType = StoryNodeType.StoryCollection, BannerUrl = GetEventBannerUrl("act23mini"), YouTubePvId = "ptTcDSQF8nw", Episodes = [new StoryEpisodeInfo { StoryId = "im_1", StoryCode = "IM-1", StoryName = "In Memoria", StoryPath = "activities/act23mini/level_act23mini_01" }] }
            ];
        }

        private static readonly Dictionary<string, string> FallbackBanners = new(StringComparer.OrdinalIgnoreCase)
        {
            ["act20mini"] = $"{AVG_BG_CDN_BASE}/33_g4_srctheater.png",
            ["act21mini"] = $"{AVG_BG_CDN_BASE}/bg_jungle_1.png",
            ["act22mini"] = $"{AVG_BG_CDN_BASE}/27_g26_dusk_wild.png",
            ["act23mini"] = $"{AVG_BG_CDN_BASE}/37_g10_wildbattlefield.png",
            ["act46side"] = $"{AVG_BG_CDN_BASE}/25_g05_mountaincity_d.png",
            ["act47side"] = $"{AVG_BG_CDN_BASE}/42_g1_mine.png",
            ["act48side"] = $"{AVG_BG_CDN_BASE}/26_g1_laterano_cathedralfront.png",
            ["act49side"] = $"{AVG_BG_CDN_BASE}/25_g01_yanstreet_d.png",
            ["act50side"] = $"{AVG_BG_CDN_BASE}/bg_thundercloud.png",
            ["act51side"] = $"{AVG_BG_CDN_BASE}/21_G4_victoria_street_d_ruins.png",
            ["act52side"] = $"{AVG_BG_CDN_BASE}/27_g24_cloudy_sea.png",
            ["act53side"] = $"{AVG_BG_CDN_BASE}/27_g26_dusk_wild.png",
            ["act54side"] = $"{AVG_BG_CDN_BASE}/25_g03_yandowntown_n.png"
        };

        private static string GetEventBannerUrl(string eventId)
        {
            if (string.IsNullOrWhiteSpace(eventId))
                return $"{BG_MAIN_BANNER_BASE}/zone_page_main_0.png";

            if (FallbackBanners.TryGetValue(eventId, out var fallback))
                return fallback;

            // Primary source: Official Arknights in-game event cover collage banner
            return $"https://r2.m31ns.top/img/banners/{eventId.ToLowerInvariant()}.png";
        }

        private static List<StoryEpisodeInfo> GenerateChapterEpisodes(int chapterNum, int startStage, int endStage)
        {
            var list = new List<StoryEpisodeInfo>();
            string chStr = chapterNum.ToString("D2");

            for (int s = startStage; s <= endStage; s++)
            {
                string stageStr = s.ToString("D2");
                string code = $"{chapterNum}-{s}";
                list.Add(new StoryEpisodeInfo
                {
                    StoryId = $"{chapterNum}_{s}",
                    StoryCode = code,
                    StoryName = $"Operation {code}",
                    StoryPath = $"obt/main/level_main_{chStr}-{stageStr}"
                });
            }

            return list;
        }

        private string GenerateCuratedFallbackScript(string storyId, string? title)
        {
            string opName = !string.IsNullOrEmpty(title) ? title.Split('-')[0].Trim() : "Operator";
            return $@"[PlayMusic(key=""$m_avg_normal_loop"", volume=0.7)]
[Background(image=""bg_rhodescom"")]
[charslot]
[name=""PRTS""] Accessing Rhodes Island Human Resources confidential archives...
[name=""PRTS""] Decrypting personnel service logs and psychological evaluations for {opName}.
[name=""Kal'tsit""] File clearance granted by the Medical Department.
[name=""Kal'tsit""] Throughout our campaigns, every operator brings their unique resolve and trials to Rhodes Island.
[name=""Kal'tsit""] Read through this record carefully, Doctor. Understanding our comrades is the foundation of our tactical success.";
        }

        private static string FormatFactionName(string factionId) => factionId.ToUpperInvariant() switch
        {
            "LUNGMEN" => "Lungmen Special Administrative Region",
            "RHODES" => "Rhodes Island Pharmaceuticals",
            "KAZDEL" => "Kazdel Sarkaz Court",
            "URSUS" => "Ursus Empire",
            "COLUMBIA" => "Columbia Union",
            "VICTORIA" => "Kingdom of Victoria",
            "IBERIA" => "Kingdom of Iberia",
            "KJERAG" => "Holy City of Kjerag",
            "YAN" => "Great Yan Empire",
            "LATERANO" => "Laterano Pontifical State",
            "SIRACUSA" => "Siracusa Mafia Families",
            "HIGASHI" => "Far East Higashi",
            _ => $"Region / Organization: {factionId}"
        };

        // Release Order Timestamps from order.en.json (Timo's Story Reader / Official EN Release Chronology)
        private static readonly Dictionary<string, long> ReleaseOrderTimestamps = new(StringComparer.OrdinalIgnoreCase)
        {
            ["main_0"] = 1579176000, ["main_ch0"] = 1579176000,
            ["main_1"] = 1579176001, ["main_ch1"] = 1579176001,
            ["main_2"] = 1579176002, ["main_ch2"] = 1579176002,
            ["main_3"] = 1579176003, ["main_ch3"] = 1579176003,
            ["main_4"] = 1579176004, ["main_ch4"] = 1579176004,
            ["1stact"] = 1580943600,
            ["main_5"] = 1582718400, ["main_ch5"] = 1582718400,
            ["act4d0"] = 1585177200,
            ["act3d0"] = 1588194000,
            ["act5d0"] = 1590602400,
            ["act5d1"] = 1592002800,
            ["main_6"] = 1593518400, ["main_ch6"] = 1593518400,
            ["act6d5"] = 1596056400,
            ["act7d5"] = 1598452200,
            ["act10d5"] = 1601380800,
            ["act11d0"] = 1603897200,
            ["act9d0"] = 1607612400,
            ["main_7"] = 1609329600, ["main_ch7"] = 1609329600,
            ["act12d0"] = 1614265200, ["is_1_ceobe"] = 1614265200, ["rogue_0"] = 1614265200,
            ["act13d0"] = 1616673600,
            ["act13d5"] = 1617894000,
            ["main_8"] = 1619784000, ["main_ch8"] = 1619784000,
            ["act15d0"] = 1624363200,
            ["act15d5"] = 1625583600,
            ["act16d5"] = 1627646400,
            ["act17d0"] = 1629298800,
            ["act18d0"] = 1633003200,
            ["act18d3"] = 1634828400,
            ["act7mini"] = 1639051200,
            ["act12side"] = 1642161600,
            ["act8mini"] = 1645110000,
            ["main_9"] = 1647540000, ["main_ch9"] = 1647540000,
            ["act9mini"] = 1649948400,
            ["act13side"] = 1651147200,
            ["act14side"] = 1656590400,
            ["rogue_1"] = 1657818000, ["is_2_phantom"] = 1657818000,
            ["act15side"] = 1659106800,
            ["act10mini"] = 1660824000,
            ["act16side"] = 1663340400,
            ["main_10"] = 1666180800, ["main_ch10"] = 1666180800,
            ["act17side"] = 1667487600,
            ["act18side"] = 1672142400,
            ["act20side"] = 1673611200,
            ["act11mini"] = 1676653200,
            ["act19side"] = 1678795200,
            ["act12mini"] = 1680282000,
            ["act13mini"] = 1680886800,
            ["main_11"] = 1682614800, ["main_ch11"] = 1682614800,
            ["act21side"] = 1684843200, ["rogue_2"] = 1684843200, ["is_3_mizuki"] = 1684843200,
            ["act22side"] = 1689249600,
            ["act23side"] = 1690563600,
            ["act14mini"] = 1692723600,
            ["act24side"] = 1694088000, ["act1sandbox"] = 1694088000,
            ["main_12"] = 1698148800, ["main_ch12"] = 1698148800,
            ["act25side"] = 1699376400,
            ["act26side"] = 1703160000,
            ["act27side"] = 1705424400,
            ["act15mini"] = 1709035200,
            ["rogue_3"] = 1709658000, ["is_4_sami"] = 1709658000,
            ["act28side"] = 1710867600,
            ["main_13"] = 1713268800, ["main_ch13"] = 1713268800,
            ["act29side"] = 1714496400,
            ["act30side"] = 1718971200,
            ["act16mini"] = 1720544400,
            ["act31side"] = 1722427200,
            ["sandbox_1"] = 1723050000, ["ra_1_desert"] = 1723050000,
            ["act32side"] = 1725555600,
            ["act33side"] = 1728561600,
            ["main_14"] = 1730394000, ["main_ch14"] = 1730394000,
            ["act34side"] = 1733227200,
            ["act35side"] = 1737046800,
            ["act17mini"] = 1738929600,
            ["rogue_4"] = 1739552400, ["is_5_sarkaz"] = 1739552400,
            ["act36side"] = 1741626000,
            ["act37side"] = 1744113600,
            ["act38side"] = 1745514000,
            ["act39side"] = 1749124800,
            ["act40side"] = 1752771600,
            ["act18mini"] = 1754586000,
            ["act41side"] = 1756382400,
            ["main_15"] = 1758042000, ["main_ch15"] = 1758042000,
            ["act42side"] = 1760443200,
            ["act43side"] = 1763046000,
            ["act19mini"] = 1765454400,
            ["rogue_5"] = 1766070000,
            ["act44side"] = 1768575600,
            ["act45side"] = 1770724800,
            ["main_16"] = 1773932400, ["main_ch16"] = 1773932400,
            ["act46side"] = 1776168000,
            ["act47side"] = 1779375600,
            ["act48side"] = 1782129600,
            ["act49side"] = 1784214000,
            ["act20mini"] = 1786622400,
            ["act51side"] = 1789570800,
            ["main_17"] = 1791979200
        };

        // Terra Chronological Timeline Order & Lore Notes (from guides.json method2 & method3)
        private static readonly Dictionary<string, (int Order, string ArcName, string? Note, string? Prereq)> TimelineLoreMap = new(StringComparer.OrdinalIgnoreCase)
        {
            ["act18d0"] = (1, "Ancient & Pre-Amnesia Era", "All three sections of A Walk in the Dust happen before anything else in the Terra timeline.", "Unlock: Main 01-10"),
            ["act33side"] = (2, "Babel & Kazdel Civil War (1090–1094)", "Chronicles the rise and fall of Babel, Doctor, Kal'tsit, and Queen Theresa before Chernobog.", "Read before Episode 14"),
            ["act34side"] = (2, "Babel & Kazdel Civil War (1090–1094)", "Chronicles the rise and fall of Babel, Doctor, Kal'tsit, and Queen Theresa before Chernobog.", "Read before Episode 14"),
            ["act9d0"] = (3, "Babel & Kazdel Civil War (1090–1094)", "Darknights Memoir takes place during the middle of Babel (around BB-7). Essential backstory for W, Ines & Hoederer.", "Cross-Link: Main Episode 7"),
            ["main_ch0"] = (4, "Arc 1: Reunion — Chernobog Awakening (1096)", "The Doctor awakens inside the Chernobog Sarcophagus.", null),
            ["main_ch1"] = (5, "Arc 1: Reunion — Chernobog Awakening (1096)", "Catastrophe strikes Chernobog as Rhodes Island attempts to break out.", null),
            ["main_ch2"] = (6, "Arc 1: Reunion — Lungmen Contract (1096)", "Rhodes Island negotiates a strategic alliance with Lungmen.", null),
            ["main_ch3"] = (7, "Arc 1: Reunion — Stinging Shock (1097)", "The tragedy of Skullshatterer and Misha.", null),
            ["act10d5"] = (8, "Arc 1: Reunion — Peterheim Survivors (1097)", "Flashbacks take place after Prologue and before Episode 4. Characters return in Arc 3.", "Cross-Link: Main 00-11"),
            ["main_ch4"] = (9, "Arc 1: Reunion — Burning Run (1097)", "FrostNova and the Yeti Squadron enter the fray.", null),
            ["main_ch5"] = (10, "Arc 1: Reunion — Necessary Solutions (1097)", "Ch'en and Rhodes Island counter Reunion's occupation of Lungmen.", null),
            ["act4d0"] = (11, "Arc 1: Reunion — Operational Intelligence", "Provides deeper insight into main story characters.", "Optional Vignette"),
            ["main_ch6"] = (12, "Arc 1: Reunion — Partial Necrosis (1097)", "Final battle with FrostNova and the Yeti Squadron.", "Cross-Link: The Ark (RL)"),
            ["main_ch7"] = (13, "Arc 1: Reunion — The Birth of Tragedy (1097)", "Confrontation with Patriot inside the Chernobog core city.", "Prereq: Darknights Memoir"),
            ["main_ch8"] = (14, "Arc 1: Reunion — Roaring Flame (1097)", "Conclusion of the Reunion Arc; contains flashbacks between A Walk in the Dust and Babel.", "Prereq: Darknights Memoir"),
            ["act15d0"] = (15, "Rhine Lab Plotline — Mansfield Break (1097)", "Anthony (Mountain) escapes Mansfield State Prison with Silence and Kafka.", "Starts Rhine Lab Arc"),
            ["1stact"] = (16, "Aegir / Abyssal Plotline — Grani (1097)", "Introduces Skadi and the treasure of the Knights.", "Starts Abyssal Arc"),
            ["act3d0"] = (17, "Siesta Plotline — Heart of Surging Flame (1097)", "Obsidian Festival in Siesta with Schwarz and Ceylon.", null),
            ["act12side"] = (18, "Bolívar Plotline — Dossoles Holiday (1097)", "Ch'en's investigation during the Dossoles Warrior Championship.", "Prereq: Episode 8"),
            ["act13d5"] = (19, "Kazimierz Plotline — Maria Nearl (1097)", "Blemishine enters the Kazimierz Major tournament.", "Starts Kazimierz Arc"),
            ["act9mini"] = (20, "Kazimierz Plotline — Pinus Sylvestris (1097)", "Direct bridge between Maria Nearl and Near Light.", "Prereq: Maria Nearl"),
            ["act13side"] = (21, "Kazimierz Plotline — Near Light (1097)", "The Radiant Knight returns to the Grand Knight Territory.", "Prereq: Pinus Sylvestris"),
            ["act20side"] = (21, "Kazimierz Plotline — Near Light (1097)", "The Radiant Knight returns to the Grand Knight Territory.", "Prereq: Pinus Sylvestris"),
            ["act11d0"] = (22, "Leithanien Plotline — Twilight of Wolumonde (1097)", "Folinic and Suzuran investigate the winter catastrophe in Wolumonde.", "Starts Leithanien Arc"),
            ["act5d0"] = (23, "Lungmen / Siracusa — Code of Brawl (1097)", "Penguin Logistics vs. the Siracusan mafia in Lungmen.", "Cross-Link: Siracusa & Laterano"),
            ["act10mini"] = (24, "Victoria Prelude — A Light Spark in Darkness (1098)", "Goldenglow and Quercus in Caladon; sets up the Victoria arc.", null),
            ["act14side"] = (25, "Kjerag Plotline — Break the Ice (1098)", "SilverAsh, Pramanix, and Gnosis reshape Kjerag's political future.", "Starts Kjerag Arc"),
            ["main_ch9"] = (26, "Arc 2: Victoria — Stormwatch (1098)", "Outcast and Team Rainbow vs. Dublinn in County Hillock.", "Starts Arc 2: Victoria"),
            ["act12d0"] = (27, "Acahualla Plotline — The Great Chief Returns (1098)", "Gavial and Eunectes in the Sargon rainforest.", null),
            ["main_ch10"] = (28, "Arc 2: Victoria — Shatterpoint (1098)", "Rhodes Island infiltrates Londinium occupied by the Military Commission of Kazdel.", null),
            ["main_ch11"] = (29, "Arc 2: Victoria — Return to Mist (1098)", "Allerdale, Siege, and the Steam Knights beneath Londinium.", null),
            ["act22side"] = (30, "Arc 2: Victoria — What the Firelight Casts (1098)", "Reed (Loughshinny) confronts her sister Eblana and Dublinn.", "Cross-Link: Read between Ch 11 & 12"),
            ["main_ch12"] = (31, "Arc 2: Victoria — All Quiet Under the Thunder (1098)", "Ines, Hoederer, and the Damatzi Cluster in Norport Borough.", null),
            ["main_ch13"] = (32, "Arc 2: Victoria — The Whirlpool that is Passion (1098)", "The Sanguinarch of Vampires and the march toward the Shard.", null),
            ["main_ch14"] = (33, "Arc 2: Victoria — Absolved Will Be the Seekers (1098)", "Climax of the Londinium War in the Assimilated Universe.", "Prereq: Babel"),
            ["act18mini"] = (34, "Arc 2 Epilogue — See You Soon (1098)", "Takes place during the middle of Episode 14.", "Prereq: Episode 14"),
            ["act37side"] = (35, "Arc 2 Epilogue — Ending a Grand Overture (1098)", "Bridges the aftermath of the Londinium war with Siege / Vina Victoria.", "Prereq: Episode 14"),
            ["act41side"] = (36, "Arc 2 Epilogue — When Elegies Are Ashes (1098)", "Takes place shortly after the conclusion of the Londinium Crisis.", "Prereq: Episode 14"),
            ["act18d3"] = (37, "Aegir / Seaborn — Under Tides (1098)", "Skadi and Gladiia in the ruined Iberian town of Sal Viento.", "Prereq: Grani"),
            ["act16side"] = (38, "Laterano Plotline — Guiding Ahead (1099)", "Fiammetta, Enforcer, and Andoain at the Laterano Summit of Nations.", "Starts Laterano Arc"),
            ["act27side"] = (39, "Siesta Plotline — So Long, Adele (1099)", "Eyjafjalla the Hvít Aska in New Siesta.", "Prereq: Heart of Surging Flame"),
            ["act19side"] = (41, "Rhine Lab Plotline — Dorothy's Vision (1099)", "Dorothy's Transmitter experiment at Site 359; leads directly into Lone Trail.", "Prereq: Mansfield Break"),
            ["act26side"] = (42, "Laterano Plotline — Hortus de Escapismo (1099)", "Executor the Ex Foedere and Clementia in the Ambrosius Monastery.", "Prereq: Guiding Ahead"),
            ["act21side"] = (43, "Siracusa Plotline — Il Siracusano (1099)", "Texas, Lappland, Penance, and Vigil in Volsinii.", "Prereq: Code of Brawl"),
            ["act28side"] = (43, "Siracusa / Blacksteel — Il Siracusano / Blacksteel (1099)", "Major operation chronicle in Volsinii & Davistown.", null),
            ["act18side"] = (44, "Leithanien / Aegir — Lingering Echoes / Stultifera Navis (1099)", "Aftermath of Wolumonde & Iberian Dreadnought expedition.", "Prereq: Under Tides / Wolumonde"),
            ["act25side"] = (45, "Rhine Lab Climax — Lone Trail (1099)", "Kristen Wright pierces the sky barrier above Trimounts.", "Prereq: Dorothy's Vision & Ep 8"),
            ["act30side"] = (45, "Rhine Lab / Kjerag — Lone Trail / Silberneherze (1099)", "Major milestone expedition in Terra's scientific & northern frontier.", "Prereq: Dorothy's Vision / Break the Ice"),
            ["ra_1_desert"] = (47, "Sargon Plotline — Tales Within the Sand (1099)", "Reclamation Algorithm expedition in Sargon's desert.", null),
            ["is_2_phantom"] = (50, "Crimson Troupe — Phantom & Crimson Solitaire (1099)", "All endings are canon; takes place before Act or Die.", null),
            ["act29side"] = (53, "Leithanien Climax — Zwillingstürme im Herbst (1099)", "Arturia, Viviana, Ebenholz, and the Witch King's Spire in Turm.", "Prereq: Lingering Echoes"),
            ["act17side"] = (54, "Aegir / Seaborn — Stultifera Navis (1099)", "The Iberian Inquisition and the Abyssal Hunters board the golden dreadnought.", "Prereq: Under Tides"),
            ["is_3_mizuki"] = (56, "Aegir / Seaborn — Mizuki & Caerula Arbor (1099)", "Ending 1 is canon; alternate endings explore Seaborn futures.", "Prereq: Stultifera Navis"),
            ["act38side"] = (57, "Siracusa Plotline — I Portatori dei Velluti (1100)", "Lappland the Decadenza and the birth of Nuova Volsinii.", "Prereq: Il Siracusano"),
            ["act20mini"] = (58, "Siracusa Plotline — Crossing (1100)", "Takes place after I Portatori dei Velluti.", "Prereq: I Portatori dei Velluti"),
            ["act46side"] = (62, "Kjerag Plotline — Retracing Our Steps (1101)", "Follows The Rides to Lake Silberneherze.", "Prereq: Silberneherze"),
            ["act15mini"] = (63, "Sami Plotline — The Black Forest Wills A Dream (1100)", "Prelude to Expeditioner's Joklumarkar.", null),
            ["is_4_sami"] = (64, "Sami Plotline — Expeditioner's Joklumarkar (1100)", "All endings are canon; explores the northern Collapsals and Stargate.", "Prereq: Black Forest Wills A Dream"),
            ["act17mini"] = (65, "Kazdel Plotline — A Kazdelian Rescue (1100)", "Takes place after Episode 14 alongside Sarkaz's Furnaceside Fables.", "Prereq: Episode 14"),
            ["is_5_sarkaz"] = (66, "Kazdel Plotline — Sarkaz's Furnaceside Fables (1100)", "Ending 1 is canon; explores the ancient history and alternative futures of Kazdel.", "Prereq: Episode 14"),
            ["act47side"] = (67, "Columbia Plotline — Unrealized Realities (1101)", "Follows Lone Trail, Sami, and Kazdel storylines.", "Prereq: Lone Trail"),
            ["act6d5"] = (68, "Yan / Sui Plotline — Ancient Forge (1097)", "Introduces Nian and Lava in Lungmen.", "Starts Sui Siblings Arc"),
            ["act16d5"] = (69, "Yan / Sui Plotline — Who Is Real (1099)", "Dusk, Saga, and Lava the Purgatory inside the painted scroll.", "Prereq: Ancient Forge"),
            ["act15side"] = (70, "Yan / Sui Plotline — Invitation to Wine (1101)", "Ling, Lee, and Kroos in Shangshu.", "Prereq: Who Is Real"),
            ["act51side"] = (71, "Ursus / Yan — People, A People (1101)", "Takes place roughly parallel to Invitation to Wine with ancient flashbacks.", "Cross-Link: Episode 15 & 16"),
            ["act23side"] = (73, "Yan / Sui Plotline — Where Vernal Winds Will Never Blow (1101)", "Chongyue and Lin Yuhsia at the Yumen frontier fortress.", "Prereq: Invitation to Wine"),
            ["act31side"] = (74, "Yan / Sui Plotline — Here A People Sows (1102)", "Shu, Zuo Le, and the agricultural city of Dahuang.", "Prereq: Vernal Winds"),
            ["act32side"] = (74, "Yan / Sui Plotline — Here A People Sows (1102)", "Shu, Zuo Le, and the agricultural city of Dahuang.", "Prereq: Vernal Winds"),
            ["act40side"] = (75, "Yan / Sui Plotline — Such is the Joy of Our Reunion (1102)", "Yu and Blaze in Baizao.", "Prereq: Here A People Sows"),
            ["act19mini"] = (76, "Yan / Sui Plotline — Fantasy in the Mirage (1102)", "Vignette anthology set across Great Yan.", "Prereq: Joy of Our Reunion"),
            ["act49side"] = (78, "Yan / Sui Plotline — First of a Thousand Autumns (1102)", "Major Sui Sibling culmination event.", "Prereq: Fantasy in the Mirage")
        };

        private void EnrichStoryTreeMetadata(List<StoryActGroup> actGroups, List<LoreVideoItem> loreVideos)
        {
            var allNodes = new List<StoryNode>();
            foreach (var act in actGroups)
            {
                allNodes.AddRange(act.MainNodes);
                allNodes.AddRange(act.LinkedEvents);
            }

            foreach (var node in allNodes)
            {
                // 1. Enitocin Lore Video matching
                node.LoreVideo = _loreVideoService.MatchNodeToVideo(node, loreVideos);

                // 2. Release Order Timestamp & Year
                if (ReleaseOrderTimestamps.TryGetValue(node.Id, out long ts))
                {
                    node.ReleaseTimestamp = ts;
                }
                else
                {
                    // Fallback deterministic timestamp from ID digits so newer events sort at the top/end properly
                    var digits = new string(node.Id.Where(char.IsDigit).ToArray());
                    if (int.TryParse(digits, out int num))
                    {
                        node.ReleaseTimestamp = 1700000000L + (num * 864000L);
                    }
                    else
                    {
                        node.ReleaseTimestamp = 1650000000L;
                    }
                }

                var releaseDate = DateTimeOffset.FromUnixTimeSeconds(node.ReleaseTimestamp);
                node.ReleaseYear = Math.Clamp(releaseDate.Year - 2019, 1, 8);

                // 3. Terra Timeline Order & Cross-Links / Prerequisite notes
                if (TimelineLoreMap.TryGetValue(node.Id, out var loreInfo))
                {
                    node.TimelineOrderIndex = loreInfo.Order;
                    node.StorylineArcName = loreInfo.ArcName;
                    node.ReadingOrderNote = loreInfo.Note;
                    node.PrerequisiteHint = loreInfo.Prereq;
                    node.IsOptionalInOrder = loreInfo.Prereq?.Contains("Optional", StringComparison.OrdinalIgnoreCase) == true;
                }
                else
                {
                    node.TimelineOrderIndex = 100 + (int)((node.ReleaseTimestamp - 1579000000L) / 1000000L);
                }
            }
        }

        #endregion
    }
}
