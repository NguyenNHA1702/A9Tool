using System.Collections.Generic;

namespace Core.Models.Entities
{
    /// <summary>
    /// Mô hình tổng thể hồ sơ lý lịch nhân sự (Operator Bio / Dossier)
    /// </summary>
    public class OperatorHandbook
    {
        public string CharId { get; set; } = string.Empty;
        public string CodeName { get; set; } = string.Empty;
        public string DrawName { get; set; } = string.Empty; // Họa sĩ minh họa (Illustrator)
        public string? VoiceActor { get; set; }              // Diễn viên lồng tiếng (CV)

        // 1. Thông tin lý lịch cơ bản (Giới tính, nơi sinh, chủng tộc...)
        public HandbookBasicInfo BasicInfo { get; set; } = new();

        // 2. Đánh giá thể chất (Physical Exam: Sức mạnh, độ nhanh nhẹn, arts...)
        public HandbookPhysicalExam PhysicalExam { get; set; } = new();

        // 3. Tình trạng nhiễm bệnh Oripathy (Clinical Analysis)
        public string ClinicalAnalysis { get; set; } = string.Empty;
        public bool IsInfected { get; set; }
        public string InfectionBloodRate { get; set; } = "Normal";

        // 4. Các tệp tài liệu mật (Archive Files 1 -> 4)
        public List<HandbookArchiveFile> ArchiveFiles { get; set; } = [];

        // 5. Lời phê thăng cấp (Promotion Record)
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
        public string InfectionStatusSummary { get; set; } = string.Empty;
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
        public string Title { get; set; } = string.Empty;
        public string Content { get; set; } = string.Empty;
        public string UnlockCondition { get; set; } = "Trust 0%";
        public bool IsUnlocked { get; set; } = true;
    }

    #region Raw JSON Handbook Table DTOs
    public class HandbookInfoTable
    {
        [System.Text.Json.Serialization.JsonPropertyName("handbookDict")]
        public Dictionary<string, HandbookCharInfo> HandbookDict { get; set; } = [];
    }

    public class HandbookCharInfo
    {
        [System.Text.Json.Serialization.JsonPropertyName("charID")]
        public string CharID { get; set; } = string.Empty;

        [System.Text.Json.Serialization.JsonPropertyName("infoName")]
        public string InfoName { get; set; } = string.Empty;

        [System.Text.Json.Serialization.JsonPropertyName("isLimited")]
        public bool IsLimited { get; set; }

        [System.Text.Json.Serialization.JsonPropertyName("storyTextAudio")]
        public List<HandbookStoryGroup> StoryTextAudio { get; set; } = [];
    }

    public class HandbookStoryGroup
    {
        [System.Text.Json.Serialization.JsonPropertyName("storyTitle")]
        public string StoryTitle { get; set; } = string.Empty;

        [System.Text.Json.Serialization.JsonPropertyName("unLockorNot")]
        public bool UnLockorNot { get; set; }

        [System.Text.Json.Serialization.JsonPropertyName("stories")]
        public List<HandbookStoryItem> Stories { get; set; } = [];
    }

    public class HandbookStoryItem
    {
        [System.Text.Json.Serialization.JsonPropertyName("storyText")]
        public string StoryText { get; set; } = string.Empty;

        [System.Text.Json.Serialization.JsonPropertyName("unLockType")]
        public string UnLockType { get; set; } = string.Empty;

        [System.Text.Json.Serialization.JsonPropertyName("unLockParam")]
        public string UnLockParam { get; set; } = string.Empty;

        [System.Text.Json.Serialization.JsonPropertyName("unLockString")]
        public string UnLockString { get; set; } = string.Empty;
    }
    #endregion
}
