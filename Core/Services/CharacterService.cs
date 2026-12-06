using Core.DTOs.Response;
using Core.Enums;
using Core.Github.DTOs.Response;
using Core.Interfaces;
using Core.Models.Entities;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Core.Services
{
    /// <summary>
    /// Core domain service for managing and processing operator character data,
    /// including skills, modules (equipment), battle stats, and ranges.
    /// </summary>
    public class CharacterService
    {
        private readonly IGameDataRepository _gameDataRepository;
        private readonly ILogger<CharacterService> _logger;

        /// <summary>
        /// Initializes a new instance of <see cref="CharacterService"/> with the repository and logger.
        /// </summary>
        public CharacterService(IGameDataRepository gameDataRepository, ILogger<CharacterService> logger)
        {
            _gameDataRepository = gameDataRepository;
            _logger = logger;
        }

        /// <summary>
        /// Retrieves the list of all available operators.
        /// </summary>
        /// <returns>A list of <see cref="Character"/> objects.</returns>
        /// <exception cref="Exception">Thrown when character data cannot be retrieved from the repository.</exception>
        public async Task<List<Character>> GetAllAsync()
        {
            var charactersData = await _gameDataRepository.GetCharactersAsync();

            if (charactersData == null)
            {
                throw new Exception("Failed to retrieve character data.");
            }

            var list = charactersData.Values
                .Where(c => !string.IsNullOrWhiteSpace(c.Name) && c.Name != "???" && !c.Name.StartsWith("???"))
                .ToList();

            _logger.LogInformation("[GetAllAsync] Loaded {Count} Characters from CharactersAsync.", list.Count);
            return list;
        }

        /// <summary>
        /// Retrieves detailed information for a specific operator by their ID.
        /// </summary>
        /// <param name="id">The unique operator ID (e.g., "char_002_amiya").</param>
        /// <returns>The <see cref="CharacterDetail"/> if found; otherwise, null.</returns>
        public async Task<CharacterDetail?> GetByIdAsync(string id)
        {
            var detail = await _gameDataRepository.GetCharacterDetailAsync(id);
            if (detail != null)
            {
                _logger.LogInformation(
                    "[GetByIdAsync] Operator: '{Name}' ({Id}) | Rarity: {Rarity} | Profession: {Profession} | SubProfession: {SubProf} | Phases: {Phases} | Skills: {Skills} | Talents: {Talents}",
                    detail.Name, id,
                    detail.Rarity,
                    detail.Profession,
                    detail.SubProfessionId,
                    detail.Phases?.Count ?? 0,
                    detail.Skills?.Count ?? 0,
                    detail.Talents?.Count ?? 0);
            }
            else
            {
                _logger.LogWarning("[GetByIdAsync] No operator found for ID: {Id}", id);
            }
            return detail;
        }

        public async Task<string?> GetNameById(string id)
        {
            var op = await _gameDataRepository.GetCharacterDetailAsync(id);
            if (op != null)
            {
                _logger.LogInformation($"Name: {op.Name}");
                return op.Name;
            }

            _logger.LogWarning("[GetNameById] No operator found for ID: {Id}", id);
            return "unknow";
        }

        /// <summary>
        /// Resolves and formats all skills associated with an operator, parsing dynamic blackboard variables and cleaning markup.
        /// </summary>
        /// <param name="op">The detailed operator model.</param>
        /// <param name="count">Default level index used to select the primary skill type.</param>
        /// <returns>A list of formatted <see cref="SkillsForOperatorResponse"/> objects.</returns>
        public async Task<List<SkillsForOperatorResponse>> GetSkillsForOperatorAsync(CharacterDetail op, int count = 0)
        {
            var list = new List<SkillsForOperatorResponse>();
            var skillTable = await _gameDataRepository.GetSkillTableAsync();

            if (skillTable == null || op.Skills == null)
            {
                _logger.LogWarning("[GetSkillsForOperatorAsync] SkillTable is null or operator has no skills.");
                return list;
            }

            foreach (var skill in op.Skills)
            {
                _logger.LogInformation("Skill ID from op: {SkillId}", skill.SkillId);

                if (string.IsNullOrEmpty(skill.SkillId) || !skillTable.TryGetValue(skill.SkillId, out var returnSkill))
                {
                    _logger.LogWarning("Skill {SkillId} not found in skill table", skill.SkillId);
                    continue;
                }

                var returnLevels = returnSkill.Levels;
                var skillLevelDtoList = new List<SkillLevelResponse>();

                if (returnLevels != null)
                {
                    foreach (var skillLevel in returnLevels)
                    {
                        var parsedDesc = ParseBlackboard(skillLevel.Description, skillLevel.Blackboard);
                        var cleanDesc = CleanDescription(parsedDesc);

                        var skillLevelDto = new SkillLevelResponse
                        {
                            Name = skillLevel.Name,
                            Description = cleanDesc,
                            SpCost = skillLevel.SpData?.SpCost ?? 0,
                            InitSp = skillLevel.SpData?.InitSp ?? 0,
                            Duration = skillLevel.Duration,
                            RangeId = skillLevel.RangeId
                        };

                        skillLevelDtoList.Add(skillLevelDto);
                    }
                }

                var dto = new SkillsForOperatorResponse
                {
                    SkillId = skill.SkillId,
                    IconId = returnSkill.IconId,
                    SkillType = (returnLevels != null && returnLevels.Count > count) ? returnLevels[count].SkillType : (returnLevels?.FirstOrDefault()?.SkillType),
                    Levels = skillLevelDtoList,
                    LevelUpCostCond = skill.LevelUpCostCond ?? new(),
                    UnlockCond = skill.UnlockCond
                };

                _logger.LogInformation(
                    "[GetSkillsForOperatorAsync] Skill #{Index}: Id='{SkillId}', IconId='{IconId}', Type={SkillType}, Levels={LevelCount}, Masteries={MCount}",
                    list.Count, dto.SkillId, dto.IconId, dto.SkillType, dto.Levels?.Count ?? 0, dto.LevelUpCostCond?.Count ?? 0);

                list.Add(dto);
            }

            _logger.LogInformation("[GetSkillsForOperatorAsync] Total {Count} skills loaded for operator '{Name}'.", list.Count, op.Name);
            return list;
        }

        /// <summary>
        /// Retrieves all modules (equipment) assigned to an operator, ordered by unlock sequence, excluding initial badge slots.
        /// </summary>
        /// <param name="id">The unique operator ID.</param>
        /// <returns>A list of <see cref="UniEquipData"/> modules.</returns>
        public async Task<List<UniEquipData>> GetModulesByOperatorAsync(string id)
        {
            var list = new List<UniEquipData>();
            if (string.IsNullOrEmpty(id)) return list;

            var uniEquipData = await _gameDataRepository.GetUniEquipTableAsync();

            if (uniEquipData == null || uniEquipData.Count == 0) 
            {
                return list;
            }

            var shortCode = id.Contains('_') ? id.Split('_').Last() : id;

            list = uniEquipData.Values
                .Where(x => x.CharId != null && string.Equals(x.CharId, id, StringComparison.OrdinalIgnoreCase))
                // Exclude INITIAL (default badge / ORIGINAL slot) — it is already represented by slot 0 in the UI.
                .Where(x => x.Type != UniEquipType.INITIAL)
                .OrderBy(x => x.CharEquipOrder)
                .ThenBy(x => x.UniEquipId)
                .ToList();

            _logger.LogInformation("[GetModulesByOperatorAsync] For operator '{Id}' (shortCode: '{ShortCode}') found {Count} module(s).", id, shortCode, list.Count);
            foreach (var m in list)
            {
                _logger.LogInformation(
                    "  Module: UniEquipId='{UniEquipId}', Name='{Name}', TypeName='{TypeName}', CharId='{CharId}'",
                    m.UniEquipId, m.UniEquipName, m.TypeName1, m.CharId);
            }
            return list;
        }

        /// <summary>
        /// Retrieves the battle equipment configuration pack (stages, stats, buffs) for a specific equipment ID.
        /// </summary>
        /// <param name="id">The equipment pack ID (e.g., "uniequip_002_amiya").</param>
        /// <returns>The <see cref="BattleEquipPack"/> if found; otherwise, null.</returns>
        public async Task<BattleEquipPack?> GetBattleEquipAsync(string id)
        {
            var battleEquipData = await _gameDataRepository.GetBattleEquipTableAsync();

            if (battleEquipData == null)
            {
                _logger.LogWarning("[GetBattleEquipAsync] BattleEquip table returned null.");
                return null;
            }

            var pack = battleEquipData.GetValueOrDefault(id);
            if (pack != null)
            {
                _logger.LogInformation(
                    "[GetBattleEquipAsync] Found BattleEquipPack for Id='{Id}': {PhaseCount} phase(s).",
                    id, pack.Phases?.Count ?? 0);
            }
            else
            {
                _logger.LogWarning("[GetBattleEquipAsync] No BattleEquipPack found for Id='{Id}'.", id);
            }
            return pack;
        }

        /// <summary>
        /// Retrieves the list of detailed unlock missions for a specific operator module.
        /// </summary>
        /// <param name="module">The operator module entity.</param>
        /// <returns>A list of <see cref="UniEquipMissionData"/> ordered by sort index.</returns>
        public async Task<List<UniEquipMissionData>> GetMissionsForModuleAsync(UniEquipData? module)
        {
            var result = new List<UniEquipMissionData>();
            if (module == null || module.MissionList == null || module.MissionList.Count == 0)
            {
                return result;
            }

            var missionTable = await _gameDataRepository.GetUniEquipMissionTableAsync();
            if (missionTable == null || missionTable.Count == 0)
            {
                return result;
            }

            foreach (var missionId in module.MissionList)
            {
                if (string.IsNullOrEmpty(missionId)) continue;

                if (missionTable.TryGetValue(missionId, out var missionData))
                {
                    result.Add(missionData);
                }
                else
                {
                    // Fallback using raw mission ID if details are not present
                    result.Add(new UniEquipMissionData
                    {
                        UniEquipMissionId = missionId,
                        Desc = missionId
                    });
                }
            }

            return result.OrderBy(m => m.UniEquipMissionSort).ToList();
        }

        /// <summary>
        /// Interpolates dynamic formula variables within description templates using values from the blackboard dataset.
        /// </summary>
        private string? ParseBlackboard(string? description, List<BlackboardDataPair>? blackboard)
        {
            if (string.IsNullOrEmpty(description)) return description;

            if (blackboard == null || blackboard.Count == 0) return description;

            foreach (var bb in blackboard)
            {
                if (string.IsNullOrEmpty(bb.Key)) continue;

                string value;
                if (!string.IsNullOrEmpty(bb.ValueStr))
                {
                    value = bb.ValueStr;
                }
                else if (bb.Value.HasValue)
                {
                    value = FormatValue(bb.Value.Value);
                }
                else
                {
                    value = "";
                }

                description = description.Replace(bb.Key, value);
            }

            return description;
        }

        /// <summary>
        /// Formats numeric blackboard values into clean decimal or integer display strings.
        /// </summary>
        private string FormatValue(double value)
        {
            return value % 1 == 0
                ? ((int)value).ToString()
                : value.ToString("0.##");
        }

        /// <summary>
        /// Cleans and formats operator descriptions, parsing dynamic tokens like {1.6:0%}, {-0.2:0%}, stripping HTML tags.
        /// </summary>
        public static string? CleanDescription(string? description)
        {
            if (string.IsNullOrEmpty(description)) return description;

            // 1. Format percentage placeholders like {1.6:0%} -> 160% or {-0.2:0%} -> -20%
            description = Regex.Replace(description, @"\{(-?\d+(?:\.\d+)?):0(?:\.0+)?%\}", m =>
            {
                if (double.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out double val))
                {
                    return $"{(val * 100):0.#}%";
                }
                return m.Value;
            });

            // 2. Format numeric template tokens {number:format}
            description = Regex.Replace(description, @"\{(-?\d+(?:\.\d+)?)(?::[^{}]+)?\}", m => m.Groups[1].Value);

            // 3. Strip remaining raw placeholder braces like {-0.2%} or {atk_scale}
            description = Regex.Replace(description, @"\{[-+]?([a-zA-Z0-9_.]+)(?::[^{}]+)?\}", "$1");

            // 4. Strip rich-text markup tags: <@ba.kw>...</>, <color=...>
            description = Regex.Replace(description, @"<[^>]+>", "");

            return description.Trim();
        }

        /// <summary>
        /// Clears memory and disk caches in the underlying game data repository.
        /// </summary>
        public async Task ResetCache()
        {
            await _gameDataRepository.ResetCache();
        }

        /// <summary>
        /// Retrieves the attack range grid layout for a given range ID.
        /// </summary>
        /// <param name="rangeId">The unique range identifier.</param>
        /// <returns>The <see cref="RangeData"/> if found; otherwise, null.</returns>
        public async Task<RangeData?> GetRangeDataAsync(string? rangeId)
        {
            if (string.IsNullOrEmpty(rangeId)) return null;
            var table = await _gameDataRepository.GetRangeTableAsync();
            if (table != null && table.TryGetValue(rangeId, out var data))
            {
                _logger.LogInformation(
                    "[GetRangeDataAsync] RangeId='{RangeId}': {GridCount} grid point(s).",
                    rangeId, data.Grids?.Count ?? 0);
                return data;
            }
            _logger.LogWarning("[GetRangeDataAsync] RangeId='{RangeId}' not found in range table.", rangeId);
            return null;
        }

        /// <summary>
        /// Retrieves the entire item definition table.
        /// </summary>  
        public async Task<Dictionary<string, ItemData>?> GetItemTableAsync()
        {
            return await _gameDataRepository.GetItemTableAsync();
        }

        /// <summary>
        /// Retrieves item details for a specific item ID.
        /// </summary>
        public async Task<ItemData?> GetItemByIdAsync(string? itemId)
        {
            if (string.IsNullOrEmpty(itemId)) return null;
            var table = await _gameDataRepository.GetItemTableAsync();
            if (table != null && table.TryGetValue(itemId, out var item))
            {
                return item;
            }
            return null;
        }

        /// <summary>
        /// Alias for GetItemByIdAsync.
        /// </summary>
        public Task<ItemData?> GetItemAsync(string? itemId) => GetItemByIdAsync(itemId);

        public async Task<OperatorHandbook?> GetOperatorHandbookAsync(string charId)
        {
            var table = await _gameDataRepository.GetHandbookInfoTableAsync();
            HandbookCharInfo? rawInfo = null;

            if (table != null && table.HandbookDict.TryGetValue(charId, out var info))
            {
                rawInfo = info;
            }
            else
            {
                _logger.LogInformation("[GetOperatorHandbookAsync] Operator {CharId} not found in EN handbook table. Falling back to CN table...", charId);
                var cnTable = await _gameDataRepository.GetHandbookInfoTableCNAsync();
                if (cnTable != null && cnTable.HandbookDict.TryGetValue(charId, out var cnInfo))
                {
                    rawInfo = cnInfo;
                }
            }

            if (rawInfo == null)
            {
                _logger.LogWarning("[GetOperatorHandbookAsync] Operator {CharId} not found in either EN or CN handbook tables.", charId);
                return null;
            }

            var handbook = new OperatorHandbook
            {
                CharId = rawInfo.CharID,
                CodeName = rawInfo.InfoName
            };

            foreach (var g in rawInfo.StoryTextAudio)
            {
                var story = g.Stories.FirstOrDefault();

                if (story == null || string.IsNullOrWhiteSpace(story.StoryText)) continue;

                var text = story.StoryText;

                switch (g.StoryTitle)
                {
                    case "Basic Info":
                    case string t when t.Contains("基础档案"):
                        handbook.BasicInfo = ParseBasicInfo(text);
                        handbook.IsInfected = text.Contains("Infection confirmed")
                            || text.Contains("Originium crystals")
                            || text.Contains("体表可见")
                            || (text.Contains("源石感染") && !text.Contains("未见"));
                        break;
                    case "Physical Exam":
                    case string t when t.Contains("综合体检"):
                        handbook.PhysicalExam = ParsePhysicalExam(text);
                        break;
                    case "Clinical Analysis":
                    case string t when t.Contains("临床诊断分析"):
                        handbook.ClinicalAnalysis = text;
                        break;
                    case string title when title.StartsWith("Archive File") || title.Contains("档案资料"):
                        handbook.ArchiveFiles.Add(new HandbookArchiveFile
                        {
                            Title = title,
                            Content = text,
                            UnlockCondition = $"Trust {story.UnLockParam}%"
                        });
                        break;
                    case "Promotion Record":
                    case string t when t.Contains("晋升记录") || t.Contains("晋升资料"):
                        handbook.PromotionRecord = text;
                        break;
                }
            }
            return handbook;
        }

        private static HandbookPhysicalExam ParsePhysicalExam(string text)
        {
            return new HandbookPhysicalExam
            {
                PhysicalStrength = GetLineValue(text, "[Physical Strength]", "【物理强度】"),
                Mobility = GetLineValue(text, "[Mobility]", "【战场机动】"),
                PhysicalResilience = GetLineValue(text, "[Physical Resilience]", "【生理耐受】"),
                TacticalAcumen = GetLineValue(text, "[Tactical Acumen]", "【战术规划】"),
                CombatSkill = GetLineValue(text, "[Combat Skill]", "【战斗技巧】"),
                OriginiumArtsAssimilation = GetLineValue(text,
                    "[Originium Arts Assimilation]",
                    "[Originium Arts Assilimation]",
                    "[Originium Arts Adaptability]",
                    "【源石技艺适应性】")
            };
        }

        private static HandbookBasicInfo ParseBasicInfo(string text)
        {
            return new HandbookBasicInfo
            {
                Gender = GetLineValue(text, "[Gender]", "【性别】", "[Sex]"),
                CombatExperience = GetLineValue(text, "[Combat Experience]", "【战斗经验】"),
                PlaceOfBirth = GetLineValue(text, "[Place of Birth]", "【出身地】"),
                DateOfBirth = GetLineValue(text, "[Date of Birth]", "【生日】"),
                Race = GetLineValue(text, "[Race]", "【种族】"),
                Height = GetLineValue(text, "[Height]", "【身高】"),
                InfectionStatusSummary = GetLineValue(text, "[Infection Status]", "【矿石病感染情况】")
            };
        }

        private static string GetLineValue(string text, params string[] tags)
        {
            var lines = text.Split('\n');

            foreach (var line in lines)
            {
                var trimmed = line.Trim();
                foreach (var tag in tags)
                {
                    if (trimmed.StartsWith(tag, StringComparison.OrdinalIgnoreCase))
                    {
                        return trimmed.Substring(tag.Length).Trim();
                    }
                }
            }

            return "Unknown";
        }

        /// <summary>
        /// Retrieves all skins/outfits for a given operator ID from skin_table.json (with CN fallback).
        /// </summary>
        /// <summary>
        /// Retrieves all voice lines for a given operator ID from charword_table.json (with CN fallback).
        /// </summary>
        public async Task<List<CharWordData>> GetOperatorVoiceLinesAsync(string charId)
        {
            if (string.IsNullOrWhiteSpace(charId)) return new List<CharWordData>();

            var table = await _gameDataRepository.GetCharWordTableAsync();
            List<CharWordData> lines = new();

            if (table?.CharWords != null)
            {
                lines = table.CharWords.Values
                    .Where(w => string.Equals(w.CharId, charId, StringComparison.OrdinalIgnoreCase) ||
                                string.Equals(w.WordKey, charId, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(w => w.WordKey)
                    .ThenBy(w => w.VoiceIndex)
                    .ToList();
            }

            if (lines.Count == 0)
            {
                var cnTable = await _gameDataRepository.GetCharWordTableCNAsync();
                if (cnTable?.CharWords != null)
                {
                    lines = cnTable.CharWords.Values
                        .Where(w => string.Equals(w.CharId, charId, StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(w.WordKey, charId, StringComparison.OrdinalIgnoreCase))
                        .OrderBy(w => w.WordKey)
                        .ThenBy(w => w.VoiceIndex)
                        .ToList();
                }
            }

            return lines;
        }

        public async Task<List<CharSkinData>> GetOperatorSkinsAsync(string charId)
        {
            if (string.IsNullOrWhiteSpace(charId)) return new List<CharSkinData>();

            var table = await _gameDataRepository.GetSkinTableAsync();
            List<CharSkinData> skins = new();

            if (table?.CharSkins != null)
            {
                skins = table.CharSkins.Values
                    .Where(s => string.Equals(s.CharId, charId, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(s => s.DisplaySkin?.SortId ?? 0)
                    .ToList();
            }

            if (skins.Count == 0)
            {
                var cnTable = await _gameDataRepository.GetSkinTableCNAsync();
                if (cnTable?.CharSkins != null)
                {
                    skins = cnTable.CharSkins.Values
                        .Where(s => string.Equals(s.CharId, charId, StringComparison.OrdinalIgnoreCase))
                        .OrderBy(s => s.DisplaySkin?.SortId ?? 0)
                        .ToList();
                }
            }

            return skins;
        }
    }
}
