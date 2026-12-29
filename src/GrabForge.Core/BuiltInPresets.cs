namespace GrabForge.Core;

public static class BuiltInPresets
{
    // Format IDs vary by URL. Use selectors that retain the requested quality across sources.
    private const string VideoSelector = "(bestvideo[ext=mp4][height<=1080]/best[ext=mp4][height<=1080]/bestvideo[height<=1080]/best[height<=1080])";
    private const string AudioSelector = "(bestaudio[ext=m4a]/bestaudio/best[acodec!=none])";

    public static List<Preset> Create() => [
        new(1, Guid.NewGuid(), "MP4 1080p, m4a, -14LUFS", new()
        {
            VideoFormatId = VideoSelector,
            AudioFormatId = AudioSelector,
            VideoContainer = "mp4",
            Normalize = true,
            TargetLufs = -14
        }),
        new(1, Guid.NewGuid(), "MP3 44100hz cbr320kbps, -14LUFS", new()
        {
            Mode = DownloadMode.Audio,
            VideoFormatId = VideoSelector,
            AudioFormatId = AudioSelector,
            ConvertAudio = true,
            AudioFormat = "mp3",
            SampleRate = "44100",
            BitrateMode = "cbr",
            BitrateKbps = 320,
            Normalize = true,
            TargetLufs = -14
        })
    ];
}
