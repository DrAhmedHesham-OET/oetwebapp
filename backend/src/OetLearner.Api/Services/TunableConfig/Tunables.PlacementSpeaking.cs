namespace OetLearner.Api.Services.TunableConfig;

/// <summary>
/// Placement Speaking recording intake (Free Placement Test final consolidated specification, 1 Dec 2026, S-02:
/// "validate file size, duration, format, audibility ... a silent/corrupt recording is not a genuine low-proficiency
/// result"). One file per area; see <see cref="Tunables"/>. A refused upload never uses one of the candidate's
/// recordings, so these floors can never cost a candidate an attempt.
/// </summary>
public static partial class Tunables
{
    public static readonly Tunable<int> PlacementMinRecordingBytes = Int(
        "placement.min_recording_bytes", AreaPlacement, "Smallest Speaking recording",
        "A Speaking upload smaller than this is refused as empty or corrupt. The candidate is asked to record again and the refused upload does not use one of the two recordings.",
        1500, 100, 200000, "bytes");

    public static readonly Tunable<double> PlacementMinRecordingSeconds = Decimal(
        "placement.min_recording_seconds", AreaPlacement, "Shortest Speaking recording",
        "A Speaking upload whose length the server could measure and that is shorter than this is refused (the candidate records again and no recording is used). A recording whose length cannot be measured, such as a Chrome recording, is never refused on length here; the candidate's own device checks it before upload.",
        1.0, 0, 10, "seconds");
}
