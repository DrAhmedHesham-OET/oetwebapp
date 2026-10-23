namespace OetLearner.Api.Services.TunableConfig;

/// <summary>Storage, upload and media tunables (backlog ST-*). One file per area; see <see cref="Tunables"/>.</summary>
public static partial class Tunables
{
    private const string AreaStorage = "Storage";

    public static readonly Tunable<int> StorageMaxUploadMb = Int(
        "storage.max_upload_mb", AreaStorage, "Largest request body",
        "Biggest single upload request the API accepts (the production default is 1 GB). Applied per request from the admin value, so no restart is needed; chunked content uploads use their own per-file limits.",
        1024, 1, 4096, "MB", configKey: "Storage:MaxUploadBytes", configScale: 1048576);

    public static readonly Tunable<IReadOnlyList<string>> StorageAllowedAudioContentTypes = Csv(
        "storage.allowed_audio_content_types", AreaStorage, "Accepted learner audio types",
        "Comma-separated MIME types accepted for learner audio recordings. Removing a type blocks uploads of that format.",
        "audio/webm,audio/ogg,audio/mpeg,audio/mp4,audio/wav,application/octet-stream", configKey: "Storage:AllowedAudioContentTypes");

    public static readonly Tunable<IReadOnlyList<string>> StorageAllowedMediaContentTypes = Csv(
        "storage.allowed_media_content_types", AreaStorage, "Accepted media types",
        "Comma-separated MIME types accepted for admin media uploads (images, PDF, audio, captions). Only add types the platform can serve safely.",
        "image/jpeg,image/png,image/gif,image/webp,application/pdf,audio/mpeg,audio/mp4,audio/wav,audio/ogg,audio/webm,text/vtt,application/x-subrip");

    public static readonly Tunable<IReadOnlyList<string>> StorageAllowedMediaExtensions = Csv(
        "storage.allowed_media_extensions", AreaStorage, "Accepted media file extensions",
        "Comma-separated file extensions (with the dot) accepted for admin media uploads. Must agree with the media types above.",
        ".jpg,.jpeg,.png,.gif,.webp,.pdf,.mp3,.m4a,.mp4,.wav,.ogg,.webm,.vtt,.srt");

    public static readonly Tunable<int> StorageS3MultipartPartMb = Int(
        "storage.s3_multipart_part_mb", AreaStorage, "Object-store upload part size",
        "Part size used when uploading to S3-compatible storage (5 MB is the object-store minimum). Only matters when the S3 provider is active.",
        8, 5, 128, "MB");

    public static readonly Tunable<int> StorageVideoThumbnailTokenDays = Int(
        "storage.video_thumbnail_token_days", AreaStorage, "Video thumbnail link lifetime",
        "How long a signed video-thumbnail link stays valid. Links already issued keep the lifetime they were issued with.",
        7, 1, 30, "days");

    public static readonly Tunable<int> StorageLiveKitRoomEmptyTimeoutSeconds = Int(
        "storage.livekit_room_empty_timeout_seconds", AreaStorage, "Live room: kept open when empty",
        "How long a LiveKit Speaking room stays alive once every participant has left. Applies to rooms created afterwards.",
        1800, 60, 86400, "seconds");

    public static readonly Tunable<int> StorageLiveKitRoomDepartureTimeoutSeconds = Int(
        "storage.livekit_room_departure_timeout_seconds", AreaStorage, "Live room: grace after last participant leaves",
        "Grace period after the last participant disconnects before LiveKit ends the room (and its recording). Applies to rooms created afterwards.",
        30, 5, 600, "seconds");

    public static readonly Tunable<int> StorageLiveKitRoomMaxParticipants = Int(
        "storage.livekit_room_max_participants", AreaStorage, "Live room: participants allowed",
        "Most people who may be in one LiveKit Speaking room at once. Applies to rooms created afterwards.",
        8, 2, 50, "people");
}
