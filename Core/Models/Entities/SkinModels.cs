using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Core.Models.Entities
{
    /// <summary>
    /// Root model representing the skin_table.json structure.
    /// </summary>
    public class SkinTable
    {
        [JsonPropertyName("charSkins")]
        public Dictionary<string, CharSkinData> CharSkins { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Represents an individual operator skin / outfit entry.
    /// </summary>
    public class CharSkinData
    {
        [JsonPropertyName("skinId")]
        public string SkinId { get; set; } = string.Empty;

        [JsonPropertyName("charId")]
        public string CharId { get; set; } = string.Empty;

        [JsonPropertyName("illustId")]
        public string? IllustId { get; set; }

        [JsonPropertyName("avatarId")]
        public string? AvatarId { get; set; }

        [JsonPropertyName("portraitId")]
        public string? PortraitId { get; set; }

        [JsonPropertyName("buildingId")]
        public string? BuildingId { get; set; }

        [JsonPropertyName("isBuySkin")]
        public bool IsBuySkin { get; set; }

        [JsonPropertyName("displaySkin")]
        public DisplaySkinData? DisplaySkin { get; set; }

        /// <summary>
        /// Human-readable skin title (e.g. "Remnant", "The Remains of Time", "Default Outfit", "Elite 2").
        /// </summary>
        [JsonIgnore]
        public string DisplayName
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(DisplaySkin?.SkinName))
                {
                    return DisplaySkin.SkinName;
                }

                if (SkinId.EndsWith("#2", StringComparison.OrdinalIgnoreCase))
                {
                    return "Elite 2";
                }

                if (SkinId.EndsWith("#1", StringComparison.OrdinalIgnoreCase))
                {
                    return "Default";
                }

                if (!string.IsNullOrWhiteSpace(DisplaySkin?.SkinGroupName))
                {
                    return DisplaySkin.SkinGroupName;
                }

                return "Outfit";
            }
        }

        /// <summary>
        /// Illustrator / artist credit name.
        /// </summary>
        [JsonIgnore]
        public string DrawerName => (DisplaySkin?.DrawerList != null && DisplaySkin.DrawerList.Count > 0)
            ? string.Join(", ", DisplaySkin.DrawerList)
            : "Unknown";

        /// <summary>
        /// Resolves the remote high-resolution PNG splash art URL for this skin from ArknightsAssets2.
        /// </summary>
        public string GetSplashUrl()
        {
            var fileName = !string.IsNullOrWhiteSpace(PortraitId)
                ? PortraitId
                : SkinId.Replace('@', '_');

            var safeEncoded = fileName.Replace("#", "%23");
            return $"https://raw.githubusercontent.com/ArknightsAssets/ArknightsAssets2/cn/assets/dyn/arts/characters/{CharId}/{safeEncoded}.png";
        }
    }

    /// <summary>
    /// Display properties and lore background for a skin.
    /// </summary>
    public class DisplaySkinData
    {
        [JsonPropertyName("skinName")]
        public string? SkinName { get; set; }

        [JsonPropertyName("modelName")]
        public string? ModelName { get; set; }

        [JsonPropertyName("drawerList")]
        public List<string>? DrawerList { get; set; }

        [JsonPropertyName("skinGroupId")]
        public string? SkinGroupId { get; set; }

        [JsonPropertyName("skinGroupName")]
        public string? SkinGroupName { get; set; }

        [JsonPropertyName("content")]
        public string? Content { get; set; }

        [JsonPropertyName("dialog")]
        public string? Dialog { get; set; }

        [JsonPropertyName("description")]
        public string? Description { get; set; }

        [JsonPropertyName("obtainApproach")]
        public string? ObtainApproach { get; set; }

        [JsonPropertyName("sortId")]
        public int SortId { get; set; }
    }
}
