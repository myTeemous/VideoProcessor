using System.Text.Json.Serialization;

namespace VideoProcessor.Core.Domain;

/// <summary>
/// A video container an Operation can write. Its names match <see cref="MediaMetadata.Container"/> ignoring case.
/// Stored by name, so reordering the members can't change what a stored Job means.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<Container>))]
public enum Container
{
    Mp4,
    Mov,
    Webm,
    Mkv,
    Avi,
}
