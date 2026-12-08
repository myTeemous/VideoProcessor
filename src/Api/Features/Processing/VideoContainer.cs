using VideoProcessor.Core.Domain;

namespace VideoProcessor.Api.Features.Processing;

/// <summary>Finds the <see cref="Container"/> a Video is in, for the Operations that keep it (Trim and Resize).</summary>
internal static class VideoContainer
{
    /// <summary>
    /// The <see cref="Container"/> FFprobe's short name <paramref name="name"/> stands for. False for a container no
    /// Operation writes, which an operator can still allow at upload.
    /// </summary>
    public static bool TryFrom(string name, out Container container)
    {
        // Matched by name, not parsed with Enum.TryParse, which would also accept numbers such as "0".
        var matches = Enum.GetValues<Container>()
            .Where(c => string.Equals(c.ToString(), name, StringComparison.OrdinalIgnoreCase))
            .ToList();
        container = matches is [var match] ? match : default;
        return matches.Count == 1;
    }
}
