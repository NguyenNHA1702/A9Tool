

---

## 🗂️ PHÂN HỆ MỚI: PERSONNEL ARCHIVES & LORE DOSSIER (HỒ SƠ TỐI MẬT & BIO - TASK A9-453)

> [!IMPORTANT]
> **Mục tiêu phân hệ:** Xây dựng tập hồ sơ tuyệt mật (Classified Dossier) chuẩn phong cách quân sự PRTS của Rhodes Island:
> 1. **Dữ liệu gốc (`handbook_info_table.json`)**: Bóc tách tự động Thông tin cơ bản, Đánh giá thể chất (Physical Exam), Bệnh án lâm sàng Oripathy (Clinical Analysis), 4 tệp hồ sơ lưu trữ (Archive Files 1-4) và Lời phê thăng cấp (Promotion Record).
> 2. **Sườn Razor Component**: Bố cục diegetic dossier với tab cơ học, watermark logo phe phái chìm, con dấu tối mật và nút đọc truyện ký riêng `📖 Story Record`.
> 3. **Backend Service**: Hàm nạp và phân tích cú pháp handbook an toàn, có cache và fallback.

---

### 1. SƯỜN BACKEND DATA MODELS (`Core/Models/Entities/HandbookModels.cs`)

```csharp
using System.Collections.Generic;

namespace Core.Models.Entities
{
    /// <summary>
    /// Mô hình tổng thể hồ sơ lý lịch nhân sự lấy từ handbook_info_table.json.
    /// </summary>
    public class OperatorHandbook
    {
        public string CharId { get; set; } = "";
        public string CodeName { get; set; } = "";
        public string DrawName { get; set; } = ""; // Họa sĩ minh họa (Illustrator)
        public string? VoiceActor { get; set; }     // Diễn viên lồng tiếng (CV)
        
        // 1. Thông tin lý lịch cơ bản bóc tách từ 【Basic Info】
        public HandbookBasicInfo BasicInfo { get; set; } = new();

        // 2. Chỉ số kiểm tra thể chất từ 【Physical Exam】
        public HandbookPhysicalExam PhysicalExam { get; set; } = new();

        // 3. Kết quả xét nghiệm nhiễm Oripathy từ 【Clinical Analysis】
        public string ClinicalAnalysis { get; set; } = "";
        public bool IsInfected { get; set; }
        public string InfectionBloodRate { get; set; } = "Normal";

        // 4. Bốn tệp hồ sơ lưu trữ mật 【Archive File 1 -> 4】
        public List<HandbookArchiveFile> ArchiveFiles { get; set; } = [];

        // 5. Ghi chép thăng cấp 【Promotion Record】
        public string? PromotionRecord { get; set; }
    }

    public class HandbookBasicInfo
    {
        public string Gender { get; set; } = "Unknown";
        public string CombatExperience { get; set; } = "None";
        public string PlaceOfBirth { get; set; } = "Undisclosed";
        public string DateOfBirth { get; set; } = "Unknown";
        public string Race { get; set; } = "Unknown";
        public string Height { get; set; } = "Unknown";
        public string InfectionStatusSummary { get; set; } = "";
    }

    public class HandbookPhysicalExam
    {
        public string PhysicalStrength { get; set; } = "Standard";
        public string Mobility { get; set; } = "Standard";
        public string PhysicalResilience { get; set; } = "Standard";
        public string TacticalAcumen { get; set; } = "Standard";
        public string CombatSkill { get; set; } = "Standard";
        public string OriginiumArtsAssimilation { get; set; } = "Standard";
    }

    public class HandbookArchiveFile
    {
        public int FileNumber { get; set; } // 1, 2, 3, 4
        public string Title { get; set; } = ""; // "Archive File 1"
        public string Content { get; set; } = "";
        public string UnlockCondition { get; set; } = "Trust 0%"; // Trust 0%, 50%, 100%, 150%, 200%
        public bool IsUnlocked { get; set; } = true;
    }
}
```

---

### 2. SƯỜN BACKEND SERVICE LOGIC (`Core/Services/CharacterService.cs`)

```csharp
// Thêm hàm lấy hồ sơ lý lịch nhân sự vào CharacterService:
public async Task<OperatorHandbook?> GetOperatorHandbookAsync(string charId)
{
    try
    {
        // 1. Tải handbook_info_table.json từ local disk cache hoặc GitHub
        var handbookData = await _gameDataRepository.GetHandbookInfoTableAsync();
        if (handbookData == null || !handbookData.HandbookDict.TryGetValue(charId, out var rawInfo))
        {
            _logger?.LogWarning("[Handbook] Không tìm thấy hồ sơ cho Operator: {Id}", charId);
            return null;
        }

        var handbook = new OperatorHandbook
        {
            CharId = rawInfo.CharID,
            CodeName = rawInfo.InfoName,
            DrawName = rawInfo.DrawName
        };

        // 2. Bóc tách từng phần storyText trong danh sách stories
        var stories = rawInfo.StoryTextAudio?.FirstOrDefault()?.Stories ?? [];
        foreach (var story in stories)
        {
            var text = story.StoryText ?? "";
            if (text.StartsWith("【Basic Info】"))
            {
                handbook.BasicInfo = ParseBasicInfo(text);
                handbook.IsInfected = text.Contains("Originium crystals detected") || text.Contains("confirmed infected");
            }
            else if (text.StartsWith("【Physical Exam】"))
            {
                handbook.PhysicalExam = ParsePhysicalExam(text);
            }
            else if (text.StartsWith("【Clinical Analysis】"))
            {
                handbook.ClinicalAnalysis = text.Replace("【Clinical Analysis】", "").Trim();
            }
            else if (text.StartsWith("【Archive File"))
            {
                handbook.ArchiveFiles.Add(ParseArchiveFile(text, story.UnLockParam));
            }
            else if (text.StartsWith("【Promotion Record】"))
            {
                handbook.PromotionRecord = text.Replace("【Promotion Record】", "").Trim();
            }
        }

        _logger?.LogInformation("[Handbook] Đã phân tích xong hồ sơ lý lịch cho {Id} ({Files} files)", charId, handbook.ArchiveFiles.Count);
        return handbook;
    }
    catch (Exception ex)
    {
        _logger?.LogError(ex, "[Handbook Error] Lỗi phân tích handbook cho {Id}", charId);
        return null;
    }
}
```

---

### 3. SƯỜN MARKUP RAZOR COMPONENT (NHÚNG VÀO `OperatorDetail.razor` HOẶC COMPONENT RIÊNG)

```razor
<!-- =========================================================================
     PRTS CLASSIFIED DOSSIER & PERSONNEL ARCHIVES (KHUNG HỒ SƠ LÝ LỊCH TỐI MẬT)
     ========================================================================= -->
<div class="prts-dossier-wrapper">

    <!-- 1. WATERMARK CHÌM MỜ KHỔNG LỒ (LOGO PHE PHÁI / THÁP RHODES ISLAND) -->
    <div class="dossier-watermark" style="background-image: url('@GetCampLogoUrl()');"></div>

    <!-- 2. HEADER HỒ SƠ QUÂN Y / ĐIỆP VỤ (TACTICAL HEADER) -->
    <div class="dossier-header-bar">
        <div class="dossier-id-block">
            <span class="dossier-security-badge">// SECURITY CLEARANCE: LEVEL 3</span>
            <h2 class="dossier-codename">@currentBio?.CodeName.ToUpper()</h2>
            <div class="dossier-submeta">
                <span>PERSONNEL ARCHIVE // @op?.Id</span>
                <span class="meta-separator">|</span>
                <span>ILLUSTRATOR: @currentBio?.DrawName</span>
            </div>
        </div>

        <div class="dossier-actions-block">
            <!-- Nút mở trực tiếp Visual Novel Story Reader cho Operator này -->
            <button class="btn-story-record" @onclick="OpenOperatorStoryReader" title="Open Visual Novel Story Record">
                <span class="btn-icon">📖</span>
                <span class="btn-text">STORY RECORD</span>
            </button>
            <div class="classified-stamp">TOP SECRET</div>
        </div>
    </div>

    <!-- 3. BĂNG NÚT BẤM CHỌN TAB HỒ SƠ (MECHANICAL INDEX TABS) -->
    <div class="dossier-tab-strip">
        <button class="dossier-tab @(activeBioTab == "basic" ? "active" : "")" @onclick='() => switchBioTab("basic")'>
            <span class="tab-index">01</span> BASIC INFO
        </button>
        <button class="dossier-tab @(activeBioTab == "physical" ? "active" : "")" @onclick='() => switchBioTab("physical")'>
            <span class="tab-index">02</span> PHYSICAL EXAM
        </button>
        <button class="dossier-tab @(activeBioTab == "clinical" ? "active" : "")" @onclick='() => switchBioTab("clinical")'>
            <span class="tab-index">03</span> CLINICAL ANALYSIS
        </button>
        @if (currentBio?.ArchiveFiles != null)
        {
            @for (int i = 0; i < currentBio.ArchiveFiles.Count; i++)
            {
                var fileIdx = i;
                <button class="dossier-tab @(activeBioTab == $"file_{fileIdx}" ? "active" : "")" @onclick='() => switchBioTab($"file_{fileIdx}")'>
                    <span class="tab-index">0@(fileIdx + 4)</span> FILE 0@(fileIdx + 1)
                </button>
            }
        }
        @if (!string.IsNullOrEmpty(currentBio?.PromotionRecord))
        {
            <button class="dossier-tab @(activeBioTab == "promotion" ? "active" : "")" @onclick='() => switchBioTab("promotion")'>
                <span class="tab-index">★</span> PROMOTION RECORD
            </button>
        }
    </div>

    <!-- 4. KHUNG NỘI DUNG CHÍNH CỦA TỪNG TAB (DOSSIER CONTENT PANE) -->
    <div class="dossier-content-card">

        <!-- TAB 1: THÔNG TIN CƠ BẢN (BASIC INFO GRID) -->
        @if (activeBioTab == "basic")
        {
            <div class="bio-basic-grid">
                <div class="bio-field-cell">
                    <span class="field-label">Code Name</span>
                    <span class="field-value">@currentBio?.CodeName</span>
                </div>
                <div class="bio-field-cell">
                    <span class="field-label">Gender</span>
                    <span class="field-value">@currentBio?.BasicInfo.Gender</span>
                </div>
                <div class="bio-field-cell">
                    <span class="field-label">Combat Experience</span>
                    <span class="field-value">@currentBio?.BasicInfo.CombatExperience</span>
                </div>
                <div class="bio-field-cell">
                    <span class="field-label">Place of Birth</span>
                    <span class="field-value">@currentBio?.BasicInfo.PlaceOfBirth</span>
                </div>
                <div class="bio-field-cell">
                    <span class="field-label">Date of Birth</span>
                    <span class="field-value">@currentBio?.BasicInfo.DateOfBirth</span>
                </div>
                <div class="bio-field-cell">
                    <span class="field-label">Race</span>
                    <span class="field-value">@currentBio?.BasicInfo.Race</span>
                </div>
                <div class="bio-field-cell">
                    <span class="field-label">Height</span>
                    <span class="field-value">@currentBio?.BasicInfo.Height</span>
                </div>
                <div class="bio-field-cell infection-cell">
                    <span class="field-label">Infection Status</span>
                    <div class="field-value">
                        @if (currentBio?.IsInfected == true)
                        {
                            <span class="badge-infected">⚠ INFECTED // ORI-POSITIVE</span>
                        }
                        else
                        {
                            <span class="badge-non-infected">✓ NON-INFECTED // CONFIRMED</span>
                        }
                    </div>
                </div>
            </div>
        }

        <!-- TAB 2: KIỂM TRA THỂ CHẤT (PHYSICAL EXAM RADAR / BARS) -->
        else if (activeBioTab == "physical")
        {
            <div class="bio-physical-panel">
                <div class="physical-row">
                    <span class="metric-name">Physical Strength</span>
                    <span class="metric-grade @GetGradeClass(currentBio?.PhysicalExam.PhysicalStrength)">@currentBio?.PhysicalExam.PhysicalStrength</span>
                </div>
                <div class="physical-row">
                    <span class="metric-name">Mobility</span>
                    <span class="metric-grade @GetGradeClass(currentBio?.PhysicalExam.Mobility)">@currentBio?.PhysicalExam.Mobility</span>
                </div>
                <div class="physical-row">
                    <span class="metric-name">Physical Resilience</span>
                    <span class="metric-grade @GetGradeClass(currentBio?.PhysicalExam.PhysicalResilience)">@currentBio?.PhysicalExam.PhysicalResilience</span>
                </div>
                <div class="physical-row">
                    <span class="metric-name">Tactical Acumen</span>
                    <span class="metric-grade @GetGradeClass(currentBio?.PhysicalExam.TacticalAcumen)">@currentBio?.PhysicalExam.TacticalAcumen</span>
                </div>
                <div class="physical-row">
                    <span class="metric-name">Combat Skill</span>
                    <span class="metric-grade @GetGradeClass(currentBio?.PhysicalExam.CombatSkill)">@currentBio?.PhysicalExam.CombatSkill</span>
                </div>
                <div class="physical-row">
                    <span class="metric-name">Originium Arts Assimilation</span>
                    <span class="metric-grade @GetGradeClass(currentBio?.PhysicalExam.OriginiumArtsAssimilation)">@currentBio?.PhysicalExam.OriginiumArtsAssimilation</span>
                </div>
            </div>
        }

        <!-- TAB 3: BỆNH ÁN LÂM SÀNG ORIPATHY (CLINICAL ANALYSIS) -->
        else if (activeBioTab == "clinical")
        {
            <div class="bio-clinical-panel">
                <div class="medical-officer-banner">
                    <span class="medical-cross">✚</span>
                    <span>RHODES ISLAND MEDICAL DEPARTMENT // CLINICAL ANALYSIS REPORT</span>
                </div>
                <div class="clinical-text-block">
                    @((MarkupString)FormatLoreParagraphs(currentBio?.ClinicalAnalysis ?? "No medical records found."))
                </div>
                <div class="medical-signature-line">
                    <span>Attending Medical Officer: Dr. Kal'tsit</span>
                    <span class="status-stamp">VERIFIED // RHODES PHARMACEUTICAL</span>
                </div>
            </div>
        }

        <!-- TAB 4+: CÁC TỆP HỒ SƠ MẬT (ARCHIVE FILES 01 - 04) -->
        else if (activeBioTab.StartsWith("file_") && int.TryParse(activeBioTab.Replace("file_", ""), out int fileIdx) && fileIdx < currentBio?.ArchiveFiles.Count)
        {
            var file = currentBio.ArchiveFiles[fileIdx];
            <div class="bio-archive-file-panel">
                <div class="file-top-meta">
                    <span class="file-code">// RHODES_ARCHIVE_FILE_0@(fileIdx + 1)</span>
                    <span class="unlock-indicator">UNLOCK REQUIREMENT: @file.UnlockCondition</span>
                </div>
                <div class="file-narrative-text">
                    @((MarkupString)FormatLoreParagraphs(file.Content))
                </div>
            </div>
        }

        <!-- TAB CUỐI: LỜI PHÊ THĂNG CẤP (PROMOTION RECORD) -->
        else if (activeBioTab == "promotion")
        {
            <div class="bio-promotion-panel">
                <div class="promo-seal-badge">ELITE 2 OPERATOR AUTHORIZATION</div>
                <div class="promo-text-content">
                    @((MarkupString)FormatLoreParagraphs(currentBio?.PromotionRecord ?? ""))
                </div>
            </div>
        }
    </div>

</div>
```

---

### 4. SƯỜN C# CODE-BEHIND QUẢN LÝ STATE VÀ EVENT

```csharp
@code {
    // Biến trạng thái tab đang chọn
    private string activeBioTab = "basic";
    private OperatorHandbook? currentBio;
    private bool isLoadingBio = false;

    private async Task LoadOperatorBioAsync()
    {
        if (op == null || string.IsNullOrEmpty(op.Id)) return;
        isLoadingBio = true;
        
        // Gọi Service nạp handbook từ handbook_info_table.json
        // currentBio = await CharacterService.GetOperatorHandbookAsync(op.Id);
        
        isLoadingBio = false;
        StateHasChanged();
    }

    private void switchBioTab(string tabKey)
    {
        activeBioTab = tabKey;
    }

    private string GetCampLogoUrl()
    {
        var nation = op?.NationId?.ToLower() ?? "rhodes";
        return $"https://raw.githubusercontent.com/ArknightsAssets/ArknightsAssets2/en/assets/dyn/arts/camplogo/logo_{nation}.png";
    }

    private string GetGradeClass(string? grade) => grade?.Trim().ToLower() switch
    {
        "flawless" or "outstanding" => "grade-stellar",
        "excellent" => "grade-high",
        "standard" => "grade-standard",
        _ => "grade-normal"
    };

    private string FormatLoreParagraphs(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        // Chuyển ký tự xuống dòng \n thành các đoạn văn <p class="lore-para">...</p>
        var lines = raw.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
        return string.Join("", lines.Select(l => $"<p class=\"lore-p\">{l.Trim()}</p>"));
    }

    private void OpenOperatorStoryReader()
    {
        // Kích hoạt StoryReaderModal với storyId của Operator này
        // Navigation.NavigateTo($"/story?opId={op?.Id}");
    }
}
```

