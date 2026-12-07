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

public static class Containers
{
    /// <summary>
    /// The <see cref="Container"/> FFprobe's short name <paramref name="name"/> stands for. False for a container no
    /// Operation writes, which an operator can still allow at upload.
    /// </summary>
    public static bool TryFromMetadata(string name, out Container container)
    {
        // Matched by name, not parsed with Enum.TryParse, which would also accept numbers such as "0".
        var matches = Enum.GetValues<Container>()
            .Where(c => string.Equals(c.ToString(), name, StringComparison.OrdinalIgnoreCase))
            .ToList();
        container = matches is [var match] ? match : default;
        return matches.Count == 1;
    }
}
