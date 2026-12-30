using BiliLite.Models.Common;
using BiliLite.Models.Common.Player;
using BiliLite.Models.Common.Video;
using BiliLite.Models.Common.Video.PlayUrlInfos;
using BiliLite.Modules;
using BiliLite.Player;
using BiliLite.Models.Responses;
using System.IO.Compression;
using System.Security.Cryptography;
using BiliLite.Services;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

var checks = 0;
void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
    checks++;
}

var stableRelease = new NewVersionResponse { Tag = "v4.9.0", Assets = new[]
{
    new UpdateAsset { Name = "BiliLite_4.9.0.0_x64.msix", Size = 100, Digest = "sha256:" + new string('a', 64),
        Url = NewVersionResponse.Releases + "/download/v4.9.0/BiliLite_4.9.0.0_x64.msix" }
} };
Check(stableRelease.ParseVersion() == new Version(4, 9, 0, 0) && stableRelease.FindPackage("x64") != null,
    "Three-part GitHub tags resolve to four-part package identities while retaining the download URL");
using (var package = new MemoryStream())
{
    using (var archive = new ZipArchive(package, ZipArchiveMode.Create, true))
    {
        archive.CreateEntry("AppxSignature.p7x");
        using var manifest = new StreamWriter(archive.CreateEntry("AppxManifest.xml").Open());
        manifest.Write("""<Package xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10"><Identity Name="Demo" Publisher="CN=Demo" ProcessorArchitecture="x64" Version="1.2.3.4" /></Package>""");
    }
    var hash = "sha256:" + Convert.ToHexString(SHA256.HashData(package.ToArray())).ToLowerInvariant();
    var release = Newtonsoft.Json.JsonConvert.DeserializeObject<NewVersionResponse>($$"""
        {"tag_name":"v1.2.3.4","body":"Notes","assets":[{"name":"BiliLite.Release.cer"},
        {"name":"BiliLite_1.2.3.4_x64.msix","size":{{package.Length}},"digest":"{{hash}}",
        "browser_download_url":"https://github.com/Yizuka17/BiliUWP-Lite/releases/download/v1.2.3.4/BiliLite_1.2.3.4_x64.msix"}]}
        """);
    var asset = release.FindPackage("x64");
    Check(release.ParseVersion() == new Version(1, 2, 3, 4) && asset != null && release.FindPackage("arm64") == null,
        "Pick only the MSIX matching the version and installed architecture");
    using var updateClient = new HttpClient(new UpdateTestHandler(package.ToArray()));
    using var copy = new MemoryStream();
    var downloadProgress = new DownloadTestProgress();
    await UpdatePackageTransfer.DownloadAsync(updateClient, asset, copy, downloadProgress, CancellationToken.None);
    Check(copy.ToArray().SequenceEqual(package.ToArray()) && downloadProgress.Last == package.Length,
        "Follow the GitHub CDN redirect and finish at the exact release size");
    using var canceled = new CancellationTokenSource();
    canceled.Cancel();
    try
    {
        await UpdatePackageTransfer.DownloadAsync(updateClient, asset, copy, downloadProgress, canceled.Token);
        Check(false, "Transfer must honor cancellation");
    }
    catch (OperationCanceledException) { Check(copy.Length == package.Length, "Cancellation leaves no extra bytes"); }
    bool Valid(string name = "Demo", string publisher = "CN=Demo", string architecture = "x64", string version = "1.2.3.4")
    {
        package.Position = 0;
        try { asset.Verify(package, name, publisher, architecture, Version.Parse(version)); return true; }
        catch (InvalidDataException) { return false; }
    }
    Check(Valid(), "Accept the matching digest, size and manifest for Windows signature verification");
    Check(!Valid("Other") && !Valid(publisher: "CN=Other") && !Valid(architecture: "arm64") && !Valid(version: "1.2.3.5"),
        "Reject mismatched identity, publisher, architecture or version");
    asset.Size++;
    Check(!Valid(), "An incomplete download is not installable");
    asset.Size--;
    asset.Digest = "sha256:" + new string('0', 64);
    Check(!Valid(), "Mismatched release hash is rejected");
    asset.Digest = null;
    Check(release.FindPackage("x64") == null, "Missing digest disables in-app installation");
    asset.Digest = hash;
    asset.Url = "https://example.com/test.msix";
    Check(release.FindPackage("x64") == null, "Reject unexpected download URLs");
}

var tap = new TriplePress();
Check(tap.Release(254, true) && !tap.Release(254, true), "Short click invokes like once");
Check(!new TriplePress().Release(200, false), "Lost pointer capture never likes");
Check(!new TriplePress().Release(255, true), "Crossing the hold delay prevents a short click");
var interrupted = new TriplePress();
Check(!interrupted.Advance(255) && interrupted.Progress == 0, "No triple progress before the hold delay");
Check(!interrupted.Advance(855) && interrupted.Progress == 0.5, "The three rings reach halfway together");
Check(!interrupted.Release(855, true) && interrupted.Reversing, "Releasing during the animation cancels without liking");
Check(!interrupted.Advance(955) && interrupted.Progress > 0 && interrupted.Progress < 0.5, "Interrupted rings smoothly unwind");
Check(!interrupted.Advance(1055) && interrupted.Finished && interrupted.Progress == 0, "Half a ring takes 200ms to reverse");
Check(!interrupted.Advance(2000), "A canceled animation never submits a delayed triple");
var complete = new TriplePress();
Check(!complete.Advance(1454) && complete.Advance(1455), "Only a complete hold submits the triple");
Check(!complete.Advance(3000) && !complete.Release(3001, true), "Continuing to hold or releasing cannot resubmit or toggle like");

foreach (var length in new[] { 0, 1, 255, 256, 1024, 65536 })
{
    var payload = Enumerable.Range(0, length).Select(x => (byte)x).ToArray();
    var frame = BiliLite.gRPC.Api.GrpcMessageFrame.Encode(payload);
    Check(BiliLite.gRPC.Api.GrpcMessageFrame.Decode(frame).SequenceEqual(payload), $"gRPC frame round trip for {length} bytes");
}
Check(PlayerSwipeRules.IsCenter(100, 300), "Center zone includes left third boundary");
Check(PlayerSwipeRules.IsCenter(199, 300), "Center zone includes interior");
Check(!PlayerSwipeRules.IsCenter(99, 300) && !PlayerSwipeRules.IsCenter(200, 300), "Side gestures stay outside center zone");
Check(!PlayerSwipeRules.IsCenter(0, 0) && !PlayerSwipeRules.IsCenter(double.NaN, 300), "Invalid player dimensions cannot enter fullscreen");
Check(PlayerSwipeRules.Direction(0.1, 0.1) == PlayerSwipeDirection.Undecided, "Gesture ignores initial jitter");
Check(PlayerSwipeRules.Direction(4, 1) == PlayerSwipeDirection.Horizontal, "Horizontal seek uses 3 to 1 direction lock");
Check(PlayerSwipeRules.Direction(1, -4) == PlayerSwipeDirection.Vertical, "Vertical fullscreen uses 3 to 1 direction lock");
Check(PlayerSwipeRules.Direction(3, 1) == PlayerSwipeDirection.Undecided, "Ambiguous diagonal does not change volume or seek");
Check(PlayerSwipeRules.FullScreenTarget(-3, false, false, true) == true, "Center upward swipe enters fullscreen");
Check(PlayerSwipeRules.FullScreenTarget(3, true, false, true) == false, "Center downward swipe leaves fullscreen");
Check(PlayerSwipeRules.FullScreenTarget(-3, true, false, true) == null, "Upward swipe never toggles out of fullscreen");
Check(PlayerSwipeRules.FullScreenTarget(3, false, false, true) == null, "Downward swipe never toggles into fullscreen by default");
Check(PlayerSwipeRules.FullScreenTarget(3, false, true, true) == true, "Reverse setting enters fullscreen on downward swipe");
Check(PlayerSwipeRules.FullScreenTarget(-3, true, true, true) == false, "Reverse setting exits fullscreen on upward swipe");
Check(PlayerSwipeRules.FullScreenTarget(-30, false, false, false) == null, "Disabled fullscreen gesture has no effect");
Check(PlayerSwipeRules.FullScreenTarget(-2.5, false, false, true) == null, "Fullscreen threshold matches PiliPili");
Check(PlayerSwipeRules.FullScreenTarget(double.NaN, false, false, true) == null, "Invalid movement cannot toggle fullscreen");
try
{
    BiliLite.gRPC.Api.GrpcMessageFrame.Decode(new byte[] { 0, 0, 0, 1, 0, 1 });
    Check(false, "Truncated gRPC frame rejected");
}
catch (FormatException) { Check(true, "Truncated gRPC frame rejected"); }
using (var compressed = new MemoryStream())
{
    var payload = new byte[] { 8, 132, 1, 18, 1, 42 };
    using (var gzip = new System.IO.Compression.GZipStream(compressed, System.IO.Compression.CompressionMode.Compress, true)) gzip.Write(payload);
    var frame = BiliLite.gRPC.Api.GrpcMessageFrame.Encode(compressed.ToArray());
    frame[0] = 1;
    Check(BiliLite.gRPC.Api.GrpcMessageFrame.Decode(frame.Concat(new byte[] { 128, 0, 0, 0, 0 }).ToArray()).SequenceEqual(payload), "Compressed gRPC payload excludes trailing frames");
}
SettingService.Reset();
Check(DefaultVideoTypeOptions.GetCodecPriority(PlayUrlCodecMode.DASH_AV1).SequenceEqual(new[] { 13, 12, 7 }), "Preserve legacy AV1 fallback order");
Check(DefaultVideoTypeOptions.GetCodecPriority(PlayUrlCodecMode.DASH_H265).SequenceEqual(new[] { 12, 7, 13 }), "HEVC preference retains AVC fallback");
SettingService.SetValue(SettingConstants.Player.DEFAULT_VIDEO_TYPE, (int)PlayUrlCodecMode.DASH_H265);
Check(DefaultVideoTypeOptions.GetPlaybackCodecOrder() == "HEVC → AVC → AV1", "Legacy preferred HEVC is represented by the unified setting");
SettingService.SetValue(SettingConstants.Player.DEFAULT_VIDEO_TYPE, (int)PlayUrlCodecMode.DASH_AV1);
Check(DefaultVideoTypeOptions.GetPlaybackCodecOrder() == "AV1 → HEVC → AVC", "Legacy preferred AV1 is represented by the unified setting");
foreach (var order in DefaultVideoTypeOptions.FallbackOrders)
{
    SettingService.SetValue(SettingConstants.Player.CODEC_PRIORITY, order);
    Check(DefaultVideoTypeOptions.GetPlaybackCodecOrder() == order, "Unified setting preserves an explicit codec order");
    var result = DefaultVideoTypeOptions.GetCodecPriority(PlayUrlCodecMode.DASH_H264).ToArray();
    Check(result.Length == 3 && result.Distinct().Count() == 3, "Each codec attempted once");
    Check(result[0] == (order.StartsWith("AV1") ? 13 : order.StartsWith("HEVC") ? 12 : 7), "Custom priority must override the previous preferred codec");
}
SettingService.SetValue(SettingConstants.Player.CODEC_PRIORITY, "AV1 → HEVC → AVC");
Check(DefaultVideoTypeOptions.GetCodecPriority(PlayUrlCodecMode.DASH_H264, false).First() == 7, "Playback preferences must not change download codec selection");
SettingService.SetValue(SettingConstants.Player.CODEC_PRIORITY, "corrupt setting");
Check(DefaultVideoTypeOptions.GetCodecPriority(PlayUrlCodecMode.DASH_H264).First() == 7, "Invalid saved priority uses safe default");

var tracks = new[] { 30216, 30232, 30280, 30250, 30251 }.Select(x => new BiliDashAudioPlayUrlInfo { QualityID = x }).ToList();
Check(SoundQualityConstants.GetDefaultAudio(tracks).QualityID == 30280, "Automatic ordinary audio preference");
Check(SoundQualityConstants.GetDefaultAudio(tracks, -1).QualityID == 30251, "Maximum audio preference selects lossless");
Check(SoundQualityConstants.GetDefaultAudio(tracks, 30216).QualityID == 30216, "Explicit low bitrate preference is respected");
Check(SoundQualityConstants.GetDefaultAudio(tracks.Where(x => x.QualityID != 30251).ToList(), 30251).QualityID == 30280, "Unavailable explicit audio falls back");
Check(SoundQualityConstants.GetDefaultAudio(new List<BiliDashAudioPlayUrlInfo>()) == null, "Empty audio list");
Check(SoundQualityConstants.GetDefaultAudio(null) == null, "Missing audio list");
SettingService.SetValue(SettingConstants.Player.ENABLE_DEFAULT_MAX_SOUND_QUALITY, true);
Check(SoundQualityConstants.GetDefaultAudio(tracks, 30216).QualityID == 30216, "Explicit audio preference overrides automatic maximum preference");

Check(new HasSubtitleItemModel { lan = "ai-zh", lan_doc = "中文" }.IsAiGenerated, "Language marks AI subtitles");
Check(new HasSubtitleItemModel { ai_type = 1, lan_doc = "中文" }.IsAiGenerated, "API metadata marks AI subtitles");
Check(new HasSubtitleItemModel { type = 1, lan_doc = "中文" }.IsAiGenerated, "Subtitle type marks AI subtitles");
Check(!new HasSubtitleItemModel { lan = "zh-CN", lan_doc = "简体中文" }.IsAiGenerated, "Human Chinese subtitles");
Check(!new HasSubtitleItemModel().IsAiGenerated, "Missing optional subtitle metadata");

Check(!new HasSubtitleItemModel { lan_doc = "Thai" }.IsAiGenerated, "Human Thai subtitles must not be mistaken for AI");
Check(new HasSubtitleItemModel { lan_doc = "中文（AI生成）" }.IsAiGenerated, "Chinese AI label");
foreach (var mode in Enum.GetValues<SubtitlePreference>())
{
    Check(SubtitlePreferences.Select(Array.Empty<bool>(), mode, false) == -1, "No subtitle sources");
    Check(SubtitlePreferences.Select(new[] { true, false, false }, mode, false) == (mode == SubtitlePreference.Off ? -1 : 1), "Human subtitle order and off mode");
    Check(SubtitlePreferences.Select(new[] { true, true }, mode, false) == (mode == SubtitlePreference.PreferHuman ? 0 : -1), "AI-only sources while audible");
    Check(SubtitlePreferences.Select(new[] { true, true }, mode, true) == (mode == SubtitlePreference.PreferHuman || mode == SubtitlePreference.Auto ? 0 : -1), "Muted automatic preference");
}
Check(SubtitlePreferences.Select(new[] { false, true }, SubtitlePreference.PreferHuman, false) == 0, "Human first remains first");
Check(SubtitlePreferences.ResolveFontWeight(0, false) == 400, "Default subtitle weight is normal");
Check(SubtitlePreferences.ResolveFontWeight(300, false) == 300, "Subtitles follow the page weight");
Check(SubtitlePreferences.ResolveFontWeight(300, true) == 700, "Subtitle bold overrides a light page weight");
Check(SubtitlePreferences.ResolveFontWeight(900, true) == 900, "Subtitle bold preserves a heavier page weight");
Check(SubtitlePreferences.ResolveFontWeight(-1, true) == 700 && SubtitlePreferences.ResolveFontWeight(1000, false) == 400,
    "Invalid page weights fall back to the subtitle defaults");
var chapters = PlayerInfoViewPoint.Normalize(new PlayerInfoViewPoint[] {
    new() { From = 120, To = 999, Content = "Ending" }, null, new() { From = -3 },
    new() { From = 0, To = 30 }, new() { From = 30, Content = "Main" },
    new() { From = 0, To = 30, Content = "Intro" }
});
Check(PlayerInfoViewPoint.Normalize(null).Count == 0, "A new video can clear all previous chapters");
Check(chapters.Select(p => p.Content).SequenceEqual(new[] { "Intro", "Main", "Ending" }),
    "Discard invalid entries, order chapters and prefer a titled duplicate");
Check(PlayerInfoViewPoint.EndAt(chapters, 0, 180) == 30 && PlayerInfoViewPoint.EndAt(chapters, 1, 180) == 120 &&
    PlayerInfoViewPoint.EndAt(chapters, 2, 180) == 180, "Use chapter ends, infer missing ends and clip to duration");
Check(PlayerSeek.TryGetTrackPosition(150, 800, 180, out var trackTime) && trackTime == 33.75,
    "A track click keeps the fractional position instead of snapping to a chapter");
Check(PlayerSeek.TryGetTrackPosition(-5, 800, 180, out trackTime) && trackTime == 0 &&
    PlayerSeek.TryGetTrackPosition(900, 800, 180, out trackTime) && trackTime == 180, "Dragging beyond either edge clamps");
Check(!PlayerSeek.TryGetTrackPosition(10, 0, 180, out _) && !PlayerSeek.TryGetTrackPosition(10, 200, 0, out _) &&
    !PlayerSeek.TryGetTrackPosition(double.NaN, 200, 180, out _) &&
    !PlayerSeek.TryGetTrackPosition(10, 200, double.PositiveInfinity, out _), "Invalid geometry or duration cannot trigger a seek");
Check(PlaybackResumePosition.Resolve(180, 600, 5) == 180, "Resume at exact last watched position");
Check(PlaybackResumePosition.Resolve(598, 600, 5) == 0, "Replay completed video from beginning");
Check(PlaybackResumePosition.Resolve(1, 600, 5) == 1, "Resume cannot become negative");
Check(PlaybackResumePosition.Resolve(double.NaN, 600, 5) == 0, "Invalid saved progress");
Check(PlaybackResumePosition.Resolve(double.PositiveInfinity, 600, 5) == 0, "Infinite saved progress");
Check(PlaybackResumePosition.Resolve(-1, 600, 5) == 0, "Server completed sentinel");
Check(PlaybackResumePosition.Resolve(700, 600, 5) == 0, "Progress beyond duration");
Check(PlaybackResumePosition.Resolve(12, 20, 30) == 12, "Short videos retain resume despite replay window");
Check(PlaybackResumePosition.Resolve(180, 0, 5) == 180, "Unknown duration preserves resume");
Check(PlaybackResumePosition.Resolve(178.12345, 600, 5) == 178.12345, "Resume retains fractional seconds without a fixed offset");
Check(PlaybackResumePosition.ShouldShowCover(53, true), "Cover mode hides the resume frame");
Check(!PlaybackResumePosition.ShouldShowCover(53, false), "Frame mode reveals the resume position");
Check(PlaybackResumePosition.ShouldShowCover(0, false), "Unwatched videos still show their cover");
Check(PlaybackResumePosition.ShouldShowCover(PlaybackResumePosition.Resolve(598, 600, 5), false), "Replaying a completed video keeps the cover");
Check(PlaybackResumePosition.ShouldShowCover(double.NaN, false) && PlaybackResumePosition.ShouldShowCover(double.PositiveInfinity, false), "Invalid positions cannot reveal a frame");
var recommendations = new List<string> { "old1", "old2" };
void MergeRecommendations(string[] items, bool prepend = true) => RecommendationRefresh.Merge(recommendations, items, x => x, x => x == "marker", () => "marker", prepend);
MergeRecommendations(new[] { "new1", "old2", "new2", "new1" });
Check(recommendations.SequenceEqual(new[] { "new1", "new2", "marker", "old1", "old2" }), "Prepend unique new cards, mark boundary, preserve old order");
MergeRecommendations(new[] { "new3", "old1" });
Check(recommendations.SequenceEqual(new[] { "new3", "marker", "new1", "new2", "old1", "old2" }), "Repeated refresh moves one marker without losing old cards");
var unchanged = recommendations.ToArray();
MergeRecommendations(new[] { "new1" });
Check(recommendations.SequenceEqual(unchanged), "Empty refresh preserves boundary");
MergeRecommendations(new[] { "bottom", "new1" }, false);
Check(recommendations.Last() == "bottom" && recommendations.Count(x => x == "marker") == 1, "Load more appends without moving marker");
recommendations.Clear();
MergeRecommendations(new[] { "initial" });
Check(recommendations.SequenceEqual(new[] { "initial" }), "Initial list has no spurious marker");
Check(RecommendationRefresh.DefaultCount == 60 && RecommendationRefresh.NormalizeCount(double.NaN) == 60,
    "A new or cleared refresh count defaults to 60");
Check(RecommendationRefresh.NormalizeCount(0) == 1 && RecommendationRefresh.NormalizeCount(999) == 120
    && RecommendationRefresh.NormalizeCount(23.9) == 23, "The refresh target is a bounded integer");
var requestCount = 0;
var refreshPages = new Queue<List<string>>(new[]
{
    new List<string> { "old1", "new1", "new1" }, new List<string>(),
    new List<string> { "new1", "new2", "new3", "new4" }
});
var collected = await RecommendationRefresh.CollectAsync<string>(3, 5, new[] { "old1" }, x => x,
    () => Task.FromResult(refreshPages.Dequeue()));
Check(collected.SequenceEqual(new[] { "new1", "new2", "new3" }), "Skip old and duplicate items and refill past a filtered page");
var sixty = await RecommendationRefresh.CollectAsync<int>(60, 12, Array.Empty<string>(), x => x.ToString(),
    () => Task.FromResult(Enumerable.Range(requestCount++ * 10, 10).ToList()));
Check(sixty.SequenceEqual(Enumerable.Range(0, 60)) && requestCount == 6, "Stop as soon as 60 unique entries arrive");
requestCount = 0;
var empty = await RecommendationRefresh.CollectAsync<string>(60, 4, new[] { "repeat" }, x => x,
    () => { requestCount++; return Task.FromResult(new List<string> { "repeat" }); });
Check(requestCount == 4 && empty.Count == 0, "Repeated pages cannot cause unbounded requests");
requestCount = 0;
var partialRefresh = await RecommendationRefresh.CollectAsync<string>(60, 12, Array.Empty<string>(), x => x,
    () => Task.FromResult(++requestCount == 1 ? new List<string> { "usable" } : null));
Check(requestCount == 2 && partialRefresh.SequenceEqual(new[] { "usable" }), "Keep usable cards if a later page fails");
SettingService.SetValue(SettingConstants.Player.CODEC_PRIORITY, "HEVC → AV1 → AVC");
Check(DefaultVideoTypeOptions.GetCodecPriority(PlayUrlCodecMode.DASH_H264).SequenceEqual(DefaultVideoTypeOptions.GetCodecPriority(PlayUrlCodecMode.DASH_AV1)), "Saved explicit codec order survives preferred-codec changes");

Check(SponsorBlockApi.Ready.AbsoluteUri == "https://bsb.prts.cc/api/ready", "Server check uses the current BSB readiness endpoint");
SettingService.SetValue(SettingConstants.Player.SPONSOR_BLOCK_API, false);
Check(SponsorBlockApi.BaseUrl == SponsorBlockApi.DefaultBaseUrl, "A legacy boolean backup cannot break server selection");
foreach (var old in new[] { "", "  ", "False", "https://www.bsbsb.top", "https://www.bsbsb.top/api/", "https://bsb.prts.cc/" })
{
    SettingService.SetValue(SettingConstants.Player.SPONSOR_BLOCK_API, old);
    Check(SponsorBlockApi.Segments("BV17x411w7KC", "279786").AbsoluteUri == "https://bsb.prts.cc/api/skipSegments?videoID=BV17x411w7KC&cid=279786", "Default and legacy server settings use the new segment API");
}
foreach (var mirror in new[] { "https://mirror.example/base/", " https://mirror.example/base/api/ " })
{
    SettingService.SetValue(SettingConstants.Player.SPONSOR_BLOCK_API, mirror);
    Check(SponsorBlockApi.Ready.AbsoluteUri == "https://mirror.example/base/api/ready", "Preserve custom server paths and add /api once");
    Check(SponsorBlockApi.Endpoint("voteOnSponsorTime").AbsoluteUri == "https://mirror.example/base/api/voteOnSponsorTime", "Votes and lookups use the same mirror");
    Check(SponsorBlockApi.Segments("a&b", "1/2").Query == "?videoID=a%26b&cid=1%2F2", "Segment lookup escapes both parameters");
}
Check(!SponsorBlockApi.IsValid("file:///tmp/api") && !SponsorBlockApi.IsValid("bad address"), "Reject invalid server settings");
SettingService.SetValue(SettingConstants.Player.SPONSOR_BLOCK_API, "");

foreach (var policy in Enum.GetValues<SponsorSkipPolicy>())
{
    Check(SponsorBlockPreferences.ShouldAutoSkip(policy, false) == (policy == SponsorSkipPolicy.Always || policy == SponsorSkipPolicy.Once), "Only automatic policies skip initially");
    Check(SponsorBlockPreferences.ShouldAutoSkip(policy, true) == (policy == SponsorSkipPolicy.Always), "Skip once permits replay, always skips again");
}
foreach (var category in SponsorBlockPreferences.Categories)
{
    SettingService.SetValue("SponsorPolicy." + category.Key, (int)SponsorSkipPolicy.Manual);
    Check(SponsorBlockPreferences.GetPolicy(category.Key) == SponsorSkipPolicy.Manual, "Each category persists independent policy");
    var color = Windows.UI.Color.FromArgb(255, 18, 52, 86);
    SponsorBlockPreferences.SaveColor(category.Key, color);
    var savedColor = SponsorBlockPreferences.GetColor(category);
    Check(savedColor.A == 255 && savedColor.R == 18 && savedColor.G == 52 && savedColor.B == 86, "Custom timeline color persists without channel loss");
}
SettingService.SetValue("SponsorPolicy.sponsor", 99);
Check(SponsorBlockPreferences.GetPolicy("sponsor") == SponsorSkipPolicy.Once, "Invalid category policy uses safe default");
double? playbackStart = null;
Check(!PlaybackTiming.HasAdvanced(ref playbackStart, 42, false, false), "Opening a paused video does not count as playback");
Check(!PlaybackTiming.HasAdvanced(ref playbackStart, 42, true, false), "Restoring history establishes a playback baseline");
Check(!PlaybackTiming.HasAdvanced(ref playbackStart, 42, true, false), "A stationary playback clock does not count as playback");
Check(!PlaybackTiming.HasAdvanced(ref playbackStart, 90, true, true), "A seek does not count as playback");
Check(!PlaybackTiming.HasAdvanced(ref playbackStart, 90, true, false), "The first sample after a seek establishes a new baseline");
Check(PlaybackTiming.HasAdvanced(ref playbackStart, 90.1, true, false), "Playback after a seek counts as viewing");
Check(!PlaybackTiming.HasAdvanced(ref playbackStart, 90.1, false, false), "Pausing resets the baseline");
Check(!PlaybackTiming.HasAdvanced(ref playbackStart, 120, true, false), "Seeking while paused does not count on resume");
Check(!PlaybackTiming.HasAdvanced(ref playbackStart, 0, true, false), "A reset clock establishes a new baseline");
Check(PlaybackTiming.HasAdvanced(ref playbackStart, 0.1, true, false), "Playback after a clock reset is recognized");
Check(!PlaybackTiming.IsInsideSegment(9.999, 10, 20), "Sponsor skip must not trigger before the boundary");
Check(PlaybackTiming.IsInsideSegment(10, 10, 20), "Skip begins at exact segment start");
Check(PlaybackTiming.IsInsideSegment(19.999, 10, 20), "Skip includes the segment interior");
Check(!PlaybackTiming.IsInsideSegment(20, 10, 20), "Skip ends at segment end without repeated seeks");
Check(!PlaybackTiming.IsInsideSegment(double.NaN, 10, 20), "Invalid player position cannot skip");
Check(!PlaybackTiming.IsInsideSegment(0, 0, 0), "Full-video labels cannot become skip ranges");
Check(DanmakuPlaybackTiming.IsBackwardJitter(10000, 9970), "Small playback-clock corrections must not clear danmaku");
Check(!DanmakuPlaybackTiming.IsBackwardJitter(10000, 9000), "A genuine backward seek still realigns danmaku");
Check(DanmakuPlaybackTiming.IsContinuousAdvance(1000, 7500, 6500, 1), "A delayed update during continuous playback is not a seek");
Check(!DanmakuPlaybackTiming.IsContinuousAdvance(1000, 7500, 100, 1), "A real forward seek is recognized");
Check(DanmakuPlaybackTiming.IsContinuousAdvance(1000, 7500, 3250, 2), "Continuity accounts for playback speed");
var lanes = new BiliLite.DanmakuLayout.DanmakuYSlotManager(60);
lanes.Begin(1000, 200, -1, null);
lanes.Occupy(0, 30, 0, 400, 200);
Check(lanes.TryGetY(30, out var y) && y == 30, "Rolling comments avoid the fixed top row and can fit exactly");
lanes.Occupy(30, 30, 1, 200, 100);
Check(!lanes.TryGetY(1, out _), "Full lanes reject a comment instead of choosing a random Y");
lanes.Begin(1000, 200, -1, null);
lanes.Occupy(0, 60, -1, 910, 30);
Check(!lanes.TryGetY(30, out _), "A long comment cannot catch a shorter one before it exits");
lanes.Begin(1000, 200, -1, null);
lanes.Occupy(0, 60, -1, 640, 30);
Check(lanes.TryGetY(30, out y) && y == 0, "A safe gap allows reuse of the lane");
lanes.Begin(1000, 200, 1, null);
lanes.Occupy(0, 60, 1, 60, 30);
Check(!lanes.TryGetY(30, out _), "Reverse rolling uses the trailing edge on the left");
lanes.Begin(1000, 100, 0, 300);
lanes.Occupy(270, 30, -1, 250, 100);
Check(lanes.TryGetY(30, out y) && y == 30, "Bottom comments search upwards from the bottom edge");
lanes.UpdateLength(18);
lanes.Begin(1000, 100, 0, null);
Check(!lanes.TryGetY(19, out _) && lanes.TryGetY(18, out _), "A smaller display area changes lane capacity immediately");
var behaviorChecks = checks;
var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../"));
var sources = Path.Combine(root, "src/BiliLite.UWP");
foreach (var path in Directory.EnumerateFiles(sources, "*.cs", SearchOption.AllDirectories).Where(x => !x.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar) && !x.Contains(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar)))
{
    var tree = CSharpSyntaxTree.ParseText(File.ReadAllText(path), new CSharpParseOptions(LanguageVersion.Preview), path);
    var errors = tree.GetDiagnostics().Where(x => x.Severity == DiagnosticSeverity.Error).ToArray();
    Check(errors.Length == 0, string.Join(Environment.NewLine, errors.Select(x => x.ToString())));
}
Console.WriteLine($"Passed {behaviorChecks} behavior checks and {checks - behaviorChecks} C# syntax checks.");

sealed class DownloadTestProgress : IProgress<long>
{
    public long Last { get; private set; }
    public void Report(long value) => Last = value;
}

sealed class UpdateTestHandler(byte[] package) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (request.RequestUri.Host == "github.com")
        {
            var redirect = new HttpResponseMessage(System.Net.HttpStatusCode.Redirect);
            redirect.Headers.Location = new Uri("https://release-assets.githubusercontent.com/test.msix");
            return Task.FromResult(redirect);
        }
        return Task.FromResult(new HttpResponseMessage { Content = new ByteArrayContent(package) });
    }
}
