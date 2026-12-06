using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Core.Models.Entities
{
    /// <summary>
    /// Represents an operator's voice line entry from charword_table.json.
    /// </summary>
    public class CharWordData
    {
        [JsonPropertyName("charWordId")]
        public string CharWordId { get; set; } = string.Empty;

        [JsonPropertyName("wordKey")]
        public string WordKey { get; set; } = string.Empty;

        [JsonPropertyName("charId")]
        public string CharId { get; set; } = string.Empty;

        [JsonPropertyName("voiceId")]
        public string VoiceId { get; set; } = string.Empty;

        [JsonPropertyName("voiceText")]
        public string VoiceText { get; set; } = string.Empty;

        [JsonPropertyName("voiceTitle")]
        public string VoiceTitle { get; set; } = string.Empty;

        [JsonPropertyName("voiceIndex")]
        public int VoiceIndex { get; set; }

        [JsonPropertyName("voiceAsset")]
        public string? VoiceAsset { get; set; }

        [JsonPropertyName("placeType")]
        public string? PlaceType { get; set; }

        /// <summary>
        /// Categorizes the voice line into functional groups for PRTS terminal navigation.
        /// </summary>
        public string Category
        {
            get
            {
                var title = VoiceTitle ?? string.Empty;
                var id = VoiceId ?? string.Empty;

                if (title.StartsWith("Talk after Promotion", System.StringComparison.OrdinalIgnoreCase) ||
                    title.StartsWith("Talk after Trust", System.StringComparison.OrdinalIgnoreCase) ||
                    title.StartsWith("Promotion", System.StringComparison.OrdinalIgnoreCase) ||
                    title.Contains("Battle Record", System.StringComparison.OrdinalIgnoreCase))
                {
                    return "PROMOTION & TRUST";
                }

                if (title.Contains("Squad", System.StringComparison.OrdinalIgnoreCase) ||
                    title.Contains("Depart", System.StringComparison.OrdinalIgnoreCase) ||
                    title.Contains("Operation", System.StringComparison.OrdinalIgnoreCase) ||
                    title.Contains("Selecting", System.StringComparison.OrdinalIgnoreCase) ||
                    title.Contains("Deployment", System.StringComparison.OrdinalIgnoreCase) ||
                    title.Contains("Battle", System.StringComparison.OrdinalIgnoreCase) ||
                    title.Contains("Result", System.StringComparison.OrdinalIgnoreCase) ||
                    title.Contains("Failure", System.StringComparison.OrdinalIgnoreCase))
                {
                    return "COMBAT & OPERATION";
                }

                if (title.Contains("Facility", System.StringComparison.OrdinalIgnoreCase) ||
                    title.Contains("Tap", System.StringComparison.OrdinalIgnoreCase) ||
                    title.Contains("Title", System.StringComparison.OrdinalIgnoreCase))
                {
                    return "FACILITY & SYSTEM";
                }

                return "DAILY & GREETING";
            }
        }

        /// <summary>
        /// Builds the primary ArknightsAssets2 raw audio URL (branch: voice).
        /// Standard audio is stored under 'voice', whereas dialect/custom assets are under 'voice_custom'.
        /// </summary>
        public string GetAudioUrl()
        {
            var asset = !string.IsNullOrWhiteSpace(VoiceAsset) ? VoiceAsset : $"{CharId}/{VoiceId}";
            var cleanAsset = asset.Trim().ToLowerInvariant();

            // Regional dialects (e.g. char_102_texas_ita) are stored in voice_custom
            if (cleanAsset.Contains("_ita") || cleanAsset.Contains("_ger") || cleanAsset.Contains("_rus"))
            {
                return $"https://raw.githubusercontent.com/ArknightsAssets/ArknightsAssets2/voice/assets/dyn/audio/sound_beta_2/voice_custom/{cleanAsset}.mp3";
            }

            return $"https://raw.githubusercontent.com/ArknightsAssets/ArknightsAssets2/voice/assets/dyn/audio/sound_beta_2/voice/{cleanAsset}.mp3";
        }

        /// <summary>
        /// Fallback audio URL in case the asset is in the other directory.
        /// </summary>
        public string GetFallbackAudioUrl()
        {
            var asset = !string.IsNullOrWhiteSpace(VoiceAsset) ? VoiceAsset : $"{CharId}/{VoiceId}";
            var cleanAsset = asset.Trim().ToLowerInvariant();

            if (cleanAsset.Contains("_ita") || cleanAsset.Contains("_ger") || cleanAsset.Contains("_rus"))
            {
                return $"https://raw.githubusercontent.com/ArknightsAssets/ArknightsAssets2/voice/assets/dyn/audio/sound_beta_2/voice/{cleanAsset}.mp3";
            }

            return $"https://raw.githubusercontent.com/ArknightsAssets/ArknightsAssets2/voice/assets/dyn/audio/sound_beta_2/voice_custom/{cleanAsset}.mp3";
        }
    }

    /// <summary>
    /// Wrapper for charword_table.json root dictionary.
    /// </summary>
    public class CharWordTable
    {
        [JsonPropertyName("charWords")]
        public Dictionary<string, CharWordData> CharWords { get; set; } = [];
    }
}
