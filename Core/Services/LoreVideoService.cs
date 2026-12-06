using Core.Models.Entities;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace Core.Services
{
    /// <summary>
    /// Dynamically synchronizes and matches Vietnamese Arknights lore summary videos
    /// from the Enitocin YouTube channel (@enitocin / UCTrPwzHPcszcn_SnuHXWxQg) via YouTube RSS
    /// with L1 RAM cache, L2 Disk cache, and fuzzy event title/ID matching.
    /// </summary>
    public class LoreVideoService
    {
        private readonly HttpClient _httpClient;
        private readonly ILogger<LoreVideoService> _logger;

        public const string EnitocinChannelId = "UCTrPwzHPcszcn_SnuHXWxQg";
        public const string EnitocinChannelUrl = "https://www.youtube.com/@enitocin";
        private const string EnitocinRssUrl = "https://www.youtube.com/feeds/videos.xml?channel_id=" + EnitocinChannelId;

        private static readonly string CacheFilePath = Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory, "Cache", "Stories", "enitocin_lore_videos_v3.json");

        private static List<LoreVideoItem>? _cachedVideos;
        private static readonly ConcurrentDictionary<string, LoreVideoItem?> _nodeMatchCache = new(StringComparer.OrdinalIgnoreCase);
        private static readonly SemaphoreSlim _syncLock = new(1, 1);

        // Seeded baseline catalog from @enitocin (ensures all 60+ videos across Main Theme, Side Stories,
        // Collaborations, Integrated Strategies, and World Lore are always instantly available).
        public static readonly List<LoreVideoItem> SeededEnitocinCatalog =
        [
            // Main Theme Chronicles (Ep 0 to Ep 16) - 17 Videos
            new LoreVideoItem { VideoId = "F6DcPb62JhM", Title = "Arknights: Tóm tắt Ep 0-1: Evil Time.", MatchedEventKey = "main_ch0", Category = "Cốt truyện chính" },
            new LoreVideoItem { VideoId = "F6DcPb62JhM", Title = "Arknights: Tóm tắt Ep 0-1: Evil Time.", MatchedEventKey = "main_ch1", Category = "Cốt truyện chính" },
            new LoreVideoItem { VideoId = "c4EEM6LvZV4", Title = "Arknights: Tóm tắt Ep 2: Separated Hearts.", MatchedEventKey = "main_ch2", Category = "Cốt truyện chính" },
            new LoreVideoItem { VideoId = "0I-lrhcNZGU", Title = "Arknights: Tóm tắt Ep 3: Stinging Shock.", MatchedEventKey = "main_ch3", Category = "Cốt truyện chính" },
            new LoreVideoItem { VideoId = "NEhS-ctsMJI", Title = "Arknights: Tóm tắt Ep 4: Burning Run.", MatchedEventKey = "main_ch4", Category = "Cốt truyện chính" },
            new LoreVideoItem { VideoId = "BFigOCPVZmU", Title = "Arknights: Tóm tắt Ep 5: Necessary Solutions.", MatchedEventKey = "main_ch5", Category = "Cốt truyện chính" },
            new LoreVideoItem { VideoId = "jwtpm8xtPlo", Title = "Arknights: Tóm tắt Ep 6: Partial Necrosis.", MatchedEventKey = "main_ch6", Category = "Cốt truyện chính" },
            new LoreVideoItem { VideoId = "ZVkrhMEFLyU", Title = "Arknights: Tóm tắt Ep 7: The Birth of Tragedy.", MatchedEventKey = "main_ch7", Category = "Cốt truyện chính" },
            new LoreVideoItem { VideoId = "HWBC5KITlvM", Title = "Arknights: Tóm tắt Ep 8: Roaring Flare.", MatchedEventKey = "main_ch8", Category = "Cốt truyện chính" },
            new LoreVideoItem { VideoId = "2YgfYydRyoY", Title = "Arknights: Tóm tắt Ep 9: Stormwatch.", MatchedEventKey = "main_ch9", Category = "Cốt truyện chính" },
            new LoreVideoItem { VideoId = "raJjq2kzWAU", Title = "Arknights: Tóm tắt Ep 10: Shatterpoint.", MatchedEventKey = "main_ch10", Category = "Cốt truyện chính" },
            new LoreVideoItem { VideoId = "oALSRJwl2ik", Title = "Arknights: Tóm tắt Ep 11: Return to Mist.", MatchedEventKey = "main_ch11", Category = "Cốt truyện chính" },
            new LoreVideoItem { VideoId = "IG1bI6rxNxw", Title = "Arknights: Tóm tắt Ep 12: All Quiet Under the Thunder.", MatchedEventKey = "main_ch12", Category = "Cốt truyện chính" },
            new LoreVideoItem { VideoId = "BbtJqYJxJjA", Title = "Arknights: Tóm tắt Ep 13: The Whirlpool that is Passion.", MatchedEventKey = "main_ch13", Category = "Cốt truyện chính" },
            new LoreVideoItem { VideoId = "4x6TPgky48w", Title = "Arknights: Nửa đầu Ep 14: Absolved Will Be the Seekers.", MatchedEventKey = "main_ch14", Category = "Cốt truyện chính" },
            new LoreVideoItem { VideoId = "zSL0DYuHuls", Title = "Arknights: Nửa sau Ep 14: Absolved Will Be the Seekers.", MatchedEventKey = "main_ch14", Category = "Cốt truyện chính" },
            new LoreVideoItem { VideoId = "l279XbCKqvY", Title = "Arknights: Tóm tắt Ep 15: Dissociative Recombination.", MatchedEventKey = "main_ch15", Category = "Cốt truyện chính" },
            new LoreVideoItem { VideoId = "wfh9agr6WB8", Title = "Arknights: Tóm tắt Ep 16: Abnormal Spectrum.", MatchedEventKey = "main_ch16", Category = "Cốt truyện chính" },

            // Cốt truyện bên lề Rhodes Island (6 videos)
            new LoreVideoItem { VideoId = "bR0mYa5CVXo", Title = "Arknights: Cốt truyện bên lề - Darknights Memoir.", MatchedEventKey = "act13side", Category = "Rhodes Island" },
            new LoreVideoItem { VideoId = "ZaIsEx3hfoY", Title = "Arknights: Cốt truyện bên lề - A Walk in the Dust.", MatchedEventKey = "act18d0", Category = "Rhodes Island" },
            new LoreVideoItem { VideoId = "fe0fEIP1n-c", Title = "Arknights: Tóm tắt Vigilo.", MatchedEventKey = "act14mini", Category = "Rhodes Island" },
            new LoreVideoItem { VideoId = "W8zZRuAOBec", Title = "Arknights: Tóm tắt Babel.", MatchedEventKey = "act34side", Category = "Rhodes Island" },
            new LoreVideoItem { VideoId = "O-y5AaRNvB8", Title = "Arknights: Tóm tắt Ending a Grand Overture.", MatchedEventKey = "act37side", Category = "Rhodes Island" },
            new LoreVideoItem { VideoId = "RO-fdAC7QcI", Title = "Arknights: Tóm tắt See You Soon.", MatchedEventKey = "act18mini", Category = "Rhodes Island" },

            // Cốt truyện bên lề Rhine Lab (4 videos)
            new LoreVideoItem { VideoId = "7wDQi0jykwA", Title = "Arknights: Cốt truyện bên lề: Mansfield Break.", MatchedEventKey = "act15d0", Category = "Rhine Lab" },
            new LoreVideoItem { VideoId = "Ud0JUffpWSs", Title = "Arknights: Cốt truyện bên lề: Dorothy's Vision.", MatchedEventKey = "act19side", Category = "Rhine Lab" },
            new LoreVideoItem { VideoId = "SIFJorEsyyw", Title = "Arknights: Cốt truyện bên lề: Lone Trail.", MatchedEventKey = "act25side", Category = "Rhine Lab" },
            new LoreVideoItem { VideoId = "Hm1A6zLlmbk", Title = "Arknights: Cốt truyện bên lề: Unrealized Realities.", MatchedEventKey = "act47side", Category = "Rhine Lab" },

            // Cốt truyện bên lề Aegir & Abyssal (3 videos)
            new LoreVideoItem { VideoId = "TT_MGp9HMxI", Title = "Arknights: Cốt truyện bên lề: Grani and the Knights' Treasure", MatchedEventKey = "1stact", Category = "Aegir" },
            new LoreVideoItem { VideoId = "lxNAnlS2jLs", Title = "Arknights: Cốt truyện bên lề: Under Tides.", MatchedEventKey = "act18d3", Category = "Aegir" },
            new LoreVideoItem { VideoId = "1EhnnOeuSeE", Title = "Arknights: Cốt truyện bên lề: Stultifera Navis.", MatchedEventKey = "act17side", Category = "Aegir" },

            // Cốt truyện bên lề Ursus (2 videos)
            new LoreVideoItem { VideoId = "em2_QcEDOn8", Title = "Arknights: Cốt truyện bên lề: Children of Ursus.", MatchedEventKey = "act10d5", Category = "Ursus" },
            new LoreVideoItem { VideoId = "HfuqfIbl30g", Title = "Arknights: Cốt truyện bên lề: People, A People.", MatchedEventKey = "act51side", Category = "Ursus" },

            // Cốt truyện bên lề Tara (2 videos)
            new LoreVideoItem { VideoId = "Vel9LR1X9aQ", Title = "Arknights: Cốt truyện bên lề: What the Firelight Casts.", MatchedEventKey = "act21side", Category = "Tara" },
            new LoreVideoItem { VideoId = "_WpCxjW3MOk", Title = "Arknights: Cốt truyện bên lề: When Elegies Are Ashes.", MatchedEventKey = "act41side", Category = "Tara" },

            // Cốt truyện bên lề Laterano (1 video)
            new LoreVideoItem { VideoId = "P0z3-LCTMs0", Title = "Arknights: Cốt truyện bên lề - Guide Ahead.", MatchedEventKey = "act16side", Category = "Laterano" },

            // Sự kiện hợp tác (1 video)
            new LoreVideoItem { VideoId = "WyQx9ybtDZE", Title = "Arknights: Tóm tắt Somniloquium Serenum (Monster Hunter Collab).", MatchedEventKey = "act24side", Category = "Sự kiện hợp tác" },

            // Cốt truyện IS (3 videos)
            new LoreVideoItem { VideoId = "28xOL8oTS0s", Title = "Tóm tắt IS 1: Ceobe's Fungimist.", MatchedEventKey = "is_1_ceobe", Category = "Cốt truyện IS" },
            new LoreVideoItem { VideoId = "rMGnxmmo7Hc", Title = "Tóm tắt IS 2: Phantom & Crimson Solitaire.", MatchedEventKey = "is_2_phantom", Category = "Cốt truyện IS" },
            new LoreVideoItem { VideoId = "Xg_KZXa00_A", Title = "Arknights: Tóm tắt IS 3: Mizuki & Caerula Arbor.", MatchedEventKey = "is_3_mizuki", Category = "Cốt truyện IS" },

            // Other Key Events
            new LoreVideoItem { VideoId = "m0k6w28q-Sg", Title = "Arknights: Cốt truyện sự kiện: Maria Nearl", MatchedEventKey = "act13d5", Category = "Cốt truyện bên lề" },
            new LoreVideoItem { VideoId = "7qS2N8P-OMQ", Title = "Arknights: Cốt truyện bên lề: Near Light", MatchedEventKey = "act20side", Category = "Cốt truyện bên lề" },
            new LoreVideoItem { VideoId = "OKNlnmqGd9A", Title = "Arknights: Cốt truyện bên lề: Il Siracusano", MatchedEventKey = "act28side", Category = "Cốt truyện bên lề" },

            // Bối cảnh thế giới (24 videos)
            new LoreVideoItem { VideoId = "ehATGIsDgpQ", Title = "Arknights Q&A: Bạn dám hỏi tôi dám trả lời, kể cả khi phải spoil.", MatchedEventKey = "world_qa", Category = "Bối cảnh thế giới" },
            new LoreVideoItem { VideoId = "GeoTWVn4gEM", Title = "Arknights số đặc biệt: Dạng sống trên hành tinh Terra.", MatchedEventKey = "world_terra_life", Category = "Bối cảnh thế giới" },
            new LoreVideoItem { VideoId = "PseoD6X1Jxs", Title = "#22 Arknights: Thảm họa, Oripathy và Quê hương của Amiya.", MatchedEventKey = "world_rim_biliton", Category = "Bối cảnh thế giới" },
            new LoreVideoItem { VideoId = "YJj3HR28_14", Title = "#21 Arknights: Câu Chuyện Của Higashi - Vùng Đất Bị Chia Cắt.", MatchedEventKey = "world_higashi", Category = "Bối cảnh thế giới" },
            new LoreVideoItem { VideoId = "oM8ObYksTsY", Title = "#20 Arknights: Hồi Sử Đại Yên - Sự Thức Tỉnh Của Sui.", MatchedEventKey = "world_yan", Category = "Bối cảnh thế giới" },
            new LoreVideoItem { VideoId = "pxkU7l2eFY8", Title = "#19 Arknights: Vùng đất Siracusa - Nơi sinh ra những con sói Mafia.", MatchedEventKey = "world_siracusa", Category = "Bối cảnh thế giới" },
            new LoreVideoItem { VideoId = "YfNNNq5UXtA", Title = "#18 Arknights: “Bản Trường Ca Kazdel” Vòng Lặp Của Sự Hủy Diệt và Tái Sinh.", MatchedEventKey = "world_kazdel", Category = "Bối cảnh thế giới" },
            new LoreVideoItem { VideoId = "oUSl-1VkG7U", Title = "#17 Arknights: Siesta - Thành Phố Cũ, Giấc Mơ Mới.", MatchedEventKey = "world_siesta", Category = "Bối cảnh thế giới" },
            new LoreVideoItem { VideoId = "h0l5e86AD2k", Title = "#16 Arknights: Rừng mưa Acahualla và cuộc di cư của tộc Durin.", MatchedEventKey = "world_durin", Category = "Bối cảnh thế giới" },
            new LoreVideoItem { VideoId = "XDdfwJflZlo", Title = "#15 Arknights: Sử thi về Minos - Ngọn Lửa và Đá Trắng.", MatchedEventKey = "world_minos", Category = "Bối cảnh thế giới" },
            new LoreVideoItem { VideoId = "mwlQI7lTJrg", Title = "#14 Arknights: \"Vương Quốc Tuyết\" - Kjerag Và Thời Kì Đổi Mới.", MatchedEventKey = "world_kjerag", Category = "Bối cảnh thế giới" },
            new LoreVideoItem { VideoId = "qqA26KA-mA0", Title = "#13 Arknights: \"Bolívar\" Chân Chính - Tro Tàn Và Tia Hy Vọng.", MatchedEventKey = "world_bolivar", Category = "Bối cảnh thế giới" },
            new LoreVideoItem { VideoId = "0yZ7hU09A-I", Title = "#12 Arknights: Liên Bang Columbia - Giấc Mơ Vĩ Đại Của Terra.", MatchedEventKey = "world_columbia", Category = "Bối cảnh thế giới" },
            new LoreVideoItem { VideoId = "9zmXFnDcEmw", Title = "#11 Arknights: Vùng Đất Băng Giá: Huyền Thoại Và Lịch Sử \"Sami\".", MatchedEventKey = "world_sami", Category = "Bối cảnh thế giới" },
            new LoreVideoItem { VideoId = "WQYINf9BIzQ", Title = "#10 Arknights: Danh Dự Hiệp Sĩ Giữa Dòng Chảy Lịch Sử Kazimierz.", MatchedEventKey = "world_kazimierz", Category = "Bối cảnh thế giới" },
            new LoreVideoItem { VideoId = "03KgcqDAc-A", Title = "#9 Arknights: Đế quốc Ursus: Biên Niên Sử Một Cường Quốc.", MatchedEventKey = "world_ursus", Category = "Bối cảnh thế giới" },
            new LoreVideoItem { VideoId = "bykkR_Y6AAw", Title = "#8 Arknights: Leithanien – Đế Chế Phù Thủy: Bản Giao Hưởng Phép Thuật.", MatchedEventKey = "world_leithanien", Category = "Bối cảnh thế giới" },
            new LoreVideoItem { VideoId = "M6oZFVvbbXg", Title = "#7 Arknights: Toàn Cảnh Lịch Sử Victoria: Đế Chế, Cách Mạng Và Tái Thiết.", MatchedEventKey = "world_victoria", Category = "Bối cảnh thế giới" },
            new LoreVideoItem { VideoId = "_Q2INUsF614", Title = "#6 Arknights: Sargon Và Dấu Chân Của Các Vị Vua.", MatchedEventKey = "world_sargon", Category = "Bối cảnh thế giới" },
            new LoreVideoItem { VideoId = "SBjM_Ite2_g", Title = "#5 Arknights: \"Aegir\" và cuộc khủng hoảng \"Seaborn\".", MatchedEventKey = "world_aegir", Category = "Bối cảnh thế giới" },
            new LoreVideoItem { VideoId = "T5yZci1A388", Title = "#4 Arknights: \"Iberia\" – Một Vương Quốc Bị Biển Cả Chôn Vùi.", MatchedEventKey = "world_iberia", Category = "Bối cảnh thế giới" },
            new LoreVideoItem { VideoId = "0nzmvZj8WW0", Title = "#3 Arknights: Nguồn gốc của \"Sankta\" và sự hình thành của Thánh Quốc \"Laterano\".", MatchedEventKey = "world_laterano", Category = "Bối cảnh thế giới" },
            new LoreVideoItem { VideoId = "fMLiWJkgYqY", Title = "#2 Arknights: Vị vua đầu tiên của \"Sarkaz\" - 10,000 năm trước công nguyên.", MatchedEventKey = "world_sarkaz_origin", Category = "Bối cảnh thế giới" },
            new LoreVideoItem { VideoId = "OnRQjoZvfJg", Title = "#1 Arknights: Thời kì \"Tiền nhiệm\" - 13,000 năm trước công nguyên.", MatchedEventKey = "world_precursor", Category = "Bối cảnh thế giới" },
        ];

        public record EnitocinPlaylist(string Title, string VietnameseTitle, string CategoryKey, string Url, int VideoCount);

        public static readonly List<EnitocinPlaylist> EnitocinPlaylists =
        [
            new EnitocinPlaylist("Main Theme Chronicles", "Cốt truyện chính", "main", "https://www.youtube.com/playlist?list=PLjAIFmDmzwmtHTBHU7jFJO9U4NKuPaBLb", 17),
            new EnitocinPlaylist("Rhodes Island Chronicles", "Cốt truyện bên lề Rhodes Island", "ri", "https://www.youtube.com/playlist?list=PLjAIFmDmzwmtrkHeESwi1mK-3yWc2DJQS", 6),
            new EnitocinPlaylist("Aegir & Abyssal Hunters", "Cốt truyện bên lề Aegir", "ae", "https://www.youtube.com/playlist?list=PLOHEKbB6-0GM", 3),
            new EnitocinPlaylist("Rhine Lab Chronicles", "Cốt truyện bên lề Rhine Lab", "rl", "https://www.youtube.com/playlist?list=PLjAIFmDmzwmvPrHFM08CFXgf5sKaKLpCd", 4),
            new EnitocinPlaylist("Ursus Chronicles", "Cốt truyện bên lề Ursus", "ur", "https://www.youtube.com/playlist?list=PLBZNQ6136s5U", 2),
            new EnitocinPlaylist("Laterano Chronicles", "Cốt truyện bên lề Laterano", "la", "https://www.youtube.com/playlist?list=PLjAIFmDmzwmt7treKBi5BCVUKxp-b5UlV", 1),
            new EnitocinPlaylist("Tara Chronicles", "Cốt truyện bên lề Tara", "ta", "https://www.youtube.com/playlist?list=PLjAIFmDmzwmvxbBXXhKJlBZpeXvnN0Z3d", 2),
            new EnitocinPlaylist("Integrated Strategies", "Cốt truyện IS", "gamemodes", "https://www.youtube.com/playlist?list=PLjAIFmDmzwmuI4nXn8goFLIPplVrS6F3y", 3),
            new EnitocinPlaylist("Collaborations", "Sự kiện hợp tác", "collab", "https://www.youtube.com/playlist?list=PLjAIFmDmzwmtE_I4Kea9GMu-3hu1Iwx_d", 1),
            new EnitocinPlaylist("World Lore & Factions", "Bối cảnh thế giới", "world", "https://www.youtube.com/playlist?list=PLjAIFmDmzwmvQ9wbUDg0QJzK239IOX-E-", 24)
        ];

        // Event ID aliases (handles historical mismatches between internal IDs and canonical event IDs)
        private static readonly Dictionary<string, string[]> EventKeywordsById = new(StringComparer.OrdinalIgnoreCase)
        {
            ["1stact"] = ["Grani and the Knights' Treasure", "Grani"],
            ["act3d0"] = ["Heart of Surging Flame", "Siesta", "Schwarz"],
            ["act5d0"] = ["Code of Brawl", "Penguin Logistics"],
            ["act10d5"] = ["Children of Ursus", "Ursus"],
            ["act11d0"] = ["Twilight of Wolumonde", "Wolumonde"],
            ["act12side"] = ["Dossoles Holiday", "Dossoles"],
            ["act13d5"] = ["Maria Nearl", "Nearl", "Blemishine", "Whislash"],
            ["act9mini"] = ["Pinus Sylvestris", "Pinus", "Fartooth"],
            ["act9d0"] = ["Darknights Memoir", "Darknights"],
            ["act13side"] = ["Darknights Memoir", "Darknights"],
            ["act14side"] = ["Break the Ice", "Kjerag", "SilverAsh"],
            ["act15d0"] = ["Mansfield Break", "Mansfield"],
            ["act16side"] = ["Guiding Ahead", "Laterano", "Fiammetta"],
            ["act18d0"] = ["A Walk in the Dust", "Walk in the Dust"],
            ["act18d3"] = ["Under Tides"],
            ["act17side"] = ["Stultifera Navis", "Stultifera"],
            ["act18side"] = ["Stultifera Navis", "Lingering Echoes"],
            ["act19side"] = ["Dorothy's Vision", "Dorothy"],
            ["act20side"] = ["Near Light", "Radiant Knight"],
            ["act21side"] = ["What the Firelight Casts", "Firelight", "Tara", "Reed"],
            ["act24side"] = ["Somniloquium Serenum", "Monster Hunter"],
            ["act25side"] = ["Lone Trail"],
            ["act27side"] = ["So Long, Adele", "Adele"],
            ["act28side"] = ["Il Siracusano", "Siracusano", "Zwillingstürme im Herbst"],
            ["act30side"] = ["The Rides to Lake Silberneherze", "Silberneherze"],
            ["act31side"] = ["Here A People Sows"],
            ["act33side"] = ["Babel"],
            ["act34side"] = ["Babel", "Path of Life"],
            ["act37side"] = ["Ending a Grand Overture", "Overture"],
            ["act18mini"] = ["See You Soon"],
            ["act41side"] = ["When Elegies Are Ashes", "Elegies"],
            ["act47side"] = ["Unrealized Realities", "Promised Land"],
            ["act51side"] = ["People, A People", "People A People", "We, the People"],
            ["is_1_ceobe"] = ["Ceobe's Fungimist", "IS1", "Ceobe"],
            ["is_2_phantom"] = ["Crimson Solitaire", "IS2", "Phantom"],
            ["is_3_mizuki"] = ["Mizuki & Caerula Arbor", "IS3", "Mizuki"],
            ["rogue_2"] = ["Mizuki & Caerula Arbor", "IS3", "Mizuki"],
            ["main_ch0"] = ["Ep 0", "Episode 0", "Evil Time", "Prologue", "Chương 0", "Chernobog"],
            ["main_ch1"] = ["Ep 1", "Episode 1", "Evil Time", "Chương 1", "Chernobog"],
            ["main_ch2"] = ["Ep 2", "Episode 2", "Separated Hearts", "Separate Paths", "Chương 2"],
            ["main_ch3"] = ["Ep 3", "Episode 3", "Stinging Shock", "Chương 3", "Skullshatterer"],
            ["main_ch4"] = ["Ep 4", "Episode 4", "Burning Run", "Chương 4"],
            ["main_ch5"] = ["Ep 5", "Episode 5", "Necessary Solutions", "Chương 5"],
            ["main_ch6"] = ["Ep 6", "Episode 6", "Partial Necrosis", "Chương 6", "FrostNova"],
            ["main_ch7"] = ["Ep 7", "Episode 7", "Birth of Tragedy", "Chương 7", "Patriot"],
            ["main_ch8"] = ["Ep 8", "Episode 8", "Roaring Flame", "Chương 8", "Talulah"],
            ["main_ch9"] = ["Ep 9", "Episode 9", "Stormwatch", "Chương 9"],
            ["main_ch10"] = ["Ep 10", "Episode 10", "Shatterpoint", "Chương 10"],
            ["main_ch11"] = ["Ep 11", "Episode 11", "Return to Mist", "Chương 11"],
            ["main_ch12"] = ["Ep 12", "Episode 12", "All Quiet Under the Thunder", "Chương 12"],
            ["main_ch13"] = ["Ep 13", "Episode 13", "The Whirlpool", "Chương 13"],
            ["main_ch14"] = ["Ep 14", "Episode 14", "Absolved Will Be the Seekers", "Chương 14"],
            ["main_ch15"] = ["Ep 15", "Episode 15", "Dissociative Recombination", "Chương 15"],
            ["main_ch16"] = ["Ep 16", "Episode 16", "Abnormal Spectrum", "Chương 16"],
            ["main_0"] = ["Ep 0", "Episode 0", "Evil Time", "Chương 0"],
            ["main_1"] = ["Ep 1", "Episode 1", "Evil Time", "Chương 1"]
        };

        public LoreVideoService(HttpClient httpClient, ILogger<LoreVideoService> logger)
        {
            _httpClient = httpClient;
            _logger = logger;
        }

        /// <summary>
        /// Ensures the Enitocin video catalog is loaded (from RAM, 12h Disk Cache, or live YouTube RSS XML).
        /// </summary>
        public async Task<List<LoreVideoItem>> EnsureLoadedAsync()
        {
            if (_cachedVideos != null && _cachedVideos.Count > 0)
            {
                return _cachedVideos;
            }

            await _syncLock.WaitAsync();
            try
            {
                if (_cachedVideos != null && _cachedVideos.Count > 0)
                {
                    return _cachedVideos;
                }

                var combined = new Dictionary<string, LoreVideoItem>(StringComparer.OrdinalIgnoreCase);
                foreach (var seed in SeededEnitocinCatalog)
                {
                    string k = $"{seed.VideoId}_{seed.MatchedEventKey ?? ""}";
                    combined[k] = seed;
                }

                // 1. Load disk cache if fresh (< 12 hours)
                bool loadedFreshDisk = false;
                if (File.Exists(CacheFilePath))
                {
                    try
                    {
                        var diskJson = await File.ReadAllTextAsync(CacheFilePath, Encoding.UTF8);
                        var diskList = JsonSerializer.Deserialize<List<LoreVideoItem>>(diskJson);
                        if (diskList != null)
                        {
                            foreach (var v in diskList)
                            {
                                if (!string.IsNullOrWhiteSpace(v.VideoId))
                                {
                                    string k = $"{v.VideoId}_{v.MatchedEventKey ?? ""}";
                                    combined[k] = v;
                                }
                            }
                        }

                        if (File.GetLastWriteTimeUtc(CacheFilePath) > DateTime.UtcNow.AddHours(-12))
                        {
                            loadedFreshDisk = true;
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogDebug(ex, "[LoreVideoService] Failed reading local RSS cache.");
                    }
                }

                // 2. Fetch live RSS XML from YouTube if cache is older than 12 hours
                if (!loadedFreshDisk)
                {
                    try
                    {
                        using var cts = new CancellationTokenSource(4500);
                        var response = await _httpClient.GetAsync(EnitocinRssUrl, cts.Token);
                        if (response.IsSuccessStatusCode)
                        {
                            var xmlText = await response.Content.ReadAsStringAsync(cts.Token);
                            var rssVideos = ParseYouTubeRssXml(xmlText);
                            foreach (var v in rssVideos)
                            {
                                if (string.IsNullOrEmpty(v.MatchedEventKey))
                                {
                                    v.MatchedEventKey = InferEventKeyFromTitle(v.Title);
                                }
                                string k = $"{v.VideoId}_{v.MatchedEventKey ?? ""}";
                                combined[k] = v;
                            }

                            var dir = Path.GetDirectoryName(CacheFilePath);
                            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                            {
                                Directory.CreateDirectory(dir);
                            }

                            var jsonOut = JsonSerializer.Serialize(combined.Values.ToList());
                            await File.WriteAllTextAsync(CacheFilePath, jsonOut, Encoding.UTF8);
                            _logger.LogInformation("[LoreVideoService] Synced {Count} videos from @enitocin RSS feed.", combined.Count);
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogDebug(ex, "[LoreVideoService] Live RSS fetch skipped or timed out; using cached/seeded catalog.");
                    }
                }

                _cachedVideos = combined.Values.ToList();
                return _cachedVideos;
            }
            finally
            {
                _syncLock.Release();
            }
        }

        public static string InferEventKeyFromTitle(string title)
        {
            if (string.IsNullOrWhiteSpace(title)) return string.Empty;
            string t = title.ToLowerInvariant();
            if (t.Contains("lone trail")) return "act25side";
            if (t.Contains("babel")) return "act34side";
            if (t.Contains("stultifera")) return "act17side";
            if (t.Contains("under tides")) return "act18d3";
            if (t.Contains("children of ursus") || t.Contains("ursus")) return "act10d5";
            if (t.Contains("dorothy")) return "act19side";
            if (t.Contains("mansfield")) return "act15d0";
            if (t.Contains("grani")) return "1stact";
            if (t.Contains("people, a people") || t.Contains("people a people")) return "act51side";
            if (t.Contains("unrealized")) return "act47side";
            if (t.Contains("mizuki") || t.Contains("is3")) return "is_3_mizuki";
            if (t.Contains("darknights")) return "act13side";
            if (t.Contains("maria nearl")) return "act13d5";
            if (t.Contains("near light")) return "act20side";
            if (t.Contains("guiding ahead")) return "act16side";
            if (t.Contains("siracusano")) return "act28side";
            if (t.Contains("firelight") || t.Contains("tara")) return "act21side";
            if (t.Contains("ep 0") || t.Contains("chương 0") || t.Contains("evil time")) return "main_ch0";
            if (t.Contains("ep 1") || t.Contains("chương 1")) return "main_ch1";
            if (t.Contains("ep 2") || t.Contains("chương 2") || t.Contains("separated hearts")) return "main_ch2";
            if (t.Contains("ep 3") || t.Contains("chương 3") || t.Contains("stinging shock")) return "main_ch3";
            if (t.Contains("ep 4") || t.Contains("chương 4") || t.Contains("burning run")) return "main_ch4";
            if (t.Contains("ep 5") || t.Contains("chương 5")) return "main_ch5";
            if (t.Contains("ep 6") || t.Contains("chương 6") || t.Contains("frostnova")) return "main_ch6";
            if (t.Contains("ep 7") || t.Contains("chương 7") || t.Contains("patriot")) return "main_ch7";
            if (t.Contains("ep 8") || t.Contains("chương 8") || t.Contains("roaring")) return "main_ch8";
            if (t.Contains("ep 9") || t.Contains("chương 9") || t.Contains("stormwatch")) return "main_ch9";
            if (t.Contains("ep 10") || t.Contains("chương 10")) return "main_ch10";
            if (t.Contains("ep 11") || t.Contains("chương 11")) return "main_ch11";
            if (t.Contains("ep 12") || t.Contains("chương 12")) return "main_ch12";
            if (t.Contains("ep 13") || t.Contains("chương 13")) return "main_ch13";
            if (t.Contains("ep 14") || t.Contains("chương 14")) return "main_ch14";
            if (t.Contains("ep 15") || t.Contains("chương 15")) return "main_ch15";
            if (t.Contains("ep 16") || t.Contains("chương 16")) return "main_ch16";
            return string.Empty;
        }

        private static List<LoreVideoItem> ParseYouTubeRssXml(string xmlText)
        {
            var list = new List<LoreVideoItem>();
            if (string.IsNullOrWhiteSpace(xmlText)) return list;

            try
            {
                var doc = XDocument.Parse(xmlText);
                XNamespace atom = "http://www.w3.org/2005/Atom";
                XNamespace yt = "http://www.youtube.com/xml/schemas/2015";

                foreach (var entry in doc.Descendants(atom + "entry"))
                {
                    string videoId = entry.Element(yt + "videoId")?.Value?.Trim() ?? string.Empty;
                    string title = entry.Element(atom + "title")?.Value?.Trim() ?? string.Empty;
                    string published = entry.Element(atom + "published")?.Value?.Trim() ?? string.Empty;

                    if (string.IsNullOrWhiteSpace(videoId) || string.IsNullOrWhiteSpace(title))
                        continue;

                    // Ignore non-lore general stream/chat videos
                    if (title.Equals("Thuần edit video", StringComparison.OrdinalIgnoreCase))
                        continue;

                    list.Add(new LoreVideoItem
                    {
                        VideoId = videoId,
                        Title = title,
                        ChannelName = "Enitocin",
                        PublishedAt = published,
                        MatchedEventKey = InferEventKeyFromTitle(title)
                    });
                }
            }
            catch { }

            return list;
        }

        /// <summary>
        /// Enriches a collection of StoryNodes in-place with matching Enitocin lore recap videos.
        /// </summary>
        public async Task EnrichStoryNodesAsync(IEnumerable<StoryNode> nodes)
        {
            var videos = await EnsureLoadedAsync();
            if (videos.Count == 0) return;

            foreach (var node in nodes)
            {
                node.LoreVideo ??= MatchNodeToVideo(node, videos);
            }
        }

        /// <summary>
        /// Finds a matching Enitocin lore summary video for a specific StoryNode using ID and fuzzy title matching.
        /// </summary>
        public LoreVideoItem? MatchNodeToVideo(StoryNode? node, List<LoreVideoItem>? videos = null)
        {
            if (node == null) return null;
            videos ??= _cachedVideos ?? SeededEnitocinCatalog;

            string cacheKey = $"{node.Id}|{node.Title}";
            if (_nodeMatchCache.TryGetValue(cacheKey, out var cached))
            {
                return cached;
            }

            string cleanNodeTitle = NormalizeForMatch(node.Title);

            // 1. Direct MatchedEventKey match (including aliases)
            foreach (var v in videos)
            {
                if (!string.IsNullOrEmpty(v.MatchedEventKey))
                {
                    if (string.Equals(v.MatchedEventKey, node.Id, StringComparison.OrdinalIgnoreCase))
                    {
                        _nodeMatchCache[cacheKey] = v;
                        return v;
                    }

                    if (EventKeywordsById.TryGetValue(node.Id, out var aliases) &&
                        aliases.Any(a => string.Equals(a, v.MatchedEventKey, StringComparison.OrdinalIgnoreCase)))
                    {
                        _nodeMatchCache[cacheKey] = v;
                        return v;
                    }
                }
            }

            // 2. Keyword alias match directly in video title
            if (EventKeywordsById.TryGetValue(node.Id, out var keywordAliases))
            {
                foreach (var alias in keywordAliases)
                {
                    string normAlias = NormalizeForMatch(alias);
                    if (string.IsNullOrWhiteSpace(normAlias) || normAlias.Length < 3) continue;
                    var found = videos.FirstOrDefault(v => NormalizeForMatch(v.Title).Contains(normAlias, StringComparison.OrdinalIgnoreCase));
                    if (found != null)
                    {
                        _nodeMatchCache[cacheKey] = found;
                        return found;
                    }
                }
            }

            // 3. Significant title phrases & substrings match (e.g. "Evil Time", "Lone Trail", "Separated Hearts")
            if (cleanNodeTitle.Length >= 4)
            {
                foreach (var v in videos)
                {
                    string normVid = NormalizeForMatch(v.Title);
                    if (normVid.Contains(cleanNodeTitle, StringComparison.OrdinalIgnoreCase) ||
                        cleanNodeTitle.Contains(normVid, StringComparison.OrdinalIgnoreCase))
                    {
                        _nodeMatchCache[cacheKey] = v;
                        return v;
                    }

                    // Check individual title phrase chunks (e.g. "Evil Time" in "Prologue: Evil Time Part 1")
                    var words = cleanNodeTitle.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    for (int i = 0; i < words.Length - 1; i++)
                    {
                        string twoWord = $"{words[i]} {words[i + 1]}";
                        if (twoWord != "part 1" && twoWord != "part 2" && twoWord != "chapter 0" && normVid.Contains(twoWord, StringComparison.OrdinalIgnoreCase))
                        {
                            _nodeMatchCache[cacheKey] = v;
                            return v;
                        }
                    }
                }
            }

            // 4. Main chapter match (e.g. Chapter 0..16 -> "Episode 14", "Chương 14", "Ep 14", "Ep 0-1")
            if (node.NodeType == StoryNodeType.MainTheme || node.Id.StartsWith("main_ch", StringComparison.OrdinalIgnoreCase))
            {
                var numMatch = System.Text.RegularExpressions.Regex.Match(node.Code ?? node.Id, @"\d+");
                if (numMatch.Success && int.TryParse(numMatch.Value, out int chNum))
                {
                    string[] patterns = [
                        $"ep {chNum}", 
                        $"ep0{chNum}", 
                        $"ep {chNum}-", 
                        $"ep {chNum} ", 
                        $"chương {chNum}", 
                        $"chuong {chNum}", 
                        $"episode {chNum}"
                    ];
                    foreach (var v in videos)
                    {
                        string normVid = NormalizeForMatch(v.Title);
                        if (patterns.Any(p => normVid.Contains(p, StringComparison.OrdinalIgnoreCase)))
                        {
                            _nodeMatchCache[cacheKey] = v;
                            return v;
                        }
                    }
                }
            }

            _nodeMatchCache[cacheKey] = null;
            return null;
        }

        private static string NormalizeForMatch(string? input)
        {
            if (string.IsNullOrWhiteSpace(input)) return string.Empty;
            var sb = new StringBuilder(input.Length);
            foreach (char c in input)
            {
                if (char.IsLetterOrDigit(c) || char.IsWhiteSpace(c))
                {
                    sb.Append(char.ToLowerInvariant(c));
                }
                else
                {
                    sb.Append(' ');
                }
            }
            return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
        }

        /// <summary>
        /// Builds a direct YouTube search URL on @enitocin's channel for events that don't have a dedicated video yet.
        /// </summary>
        public static string GetChannelSearchUrl(string? eventTitle)
        {
            string query = string.IsNullOrWhiteSpace(eventTitle) ? "Enitocin Arknights" : $"Enitocin Arknights {eventTitle.Trim()}";
            return $"https://www.youtube.com/results?search_query={Uri.EscapeDataString(query)}";
        }
    }
}
