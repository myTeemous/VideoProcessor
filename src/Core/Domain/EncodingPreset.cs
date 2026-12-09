using System.Text.Json.Serialization;

namespace VideoProcessor.Core.Domain;

/// <summary>
/// An x264 encoding preset, fastest first: slower presets spend more time to reach the same quality in a smaller file.
/// Stored by name, so reordering the members can't change what a stored Job means.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<EncodingPreset>))]
public enum EncodingPreset
{
    Ultrafast,
    Superfast,
    Veryfast,
    Faster,
    Fast,
    Medium,
    Slow,
    Slower,
    Veryslow,
}
