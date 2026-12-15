namespace OetLearner.Api.Services.TunableConfig;

public static partial class Tunables
{
    private const string QaArea = "Owner QA";
    public static readonly Tunable<bool> QaPause = Bool("qa.pause", QaArea, "Pause QA", "Stop active testing and hold approved requests. Off by default.", false);
    public static readonly Tunable<string> QaModel = Choice("qa.model", QaArea, "OpenCode Go model", "Default is the latest DeepSeek V4.1 Flash release.", "deepseek-v4.1-flash", ["deepseek-v4.1-flash", "deepseek-v4-pro"]);
    public static readonly Tunable<string> QaEffort = Choice("qa.effort", QaArea, "Reasoning", "Low, high (default) or max.", "high", ["low", "high", "max"]);
    public static readonly Tunable<int> QaFreeRam = Int("qa.free_ram", QaArea, "Available RAM before starting", "Default 6144 MiB. Range 6144–32768.", 6144, 6144, 32768, "MiB");
    public static readonly Tunable<int> QaPressure = Int("qa.cpu_pressure", QaArea, "Maximum CPU pressure", "Ten-second average. Default 20%, range 1–25%.", 20, 1, 25, "percent");
    public static readonly Tunable<int> QaRetry = Int("qa.retry", QaArea, "Retry after capacity or subscription delay", "Default 10 minutes, range 1–360.", 10, 1, 360, "minutes");
    public static readonly Tunable<int> QaDuration = Int("qa.duration", QaArea, "Maximum active run time", "Default 30 minutes, range 5–120.", 30, 5, 120, "minutes");
    public static readonly Tunable<int> QaRetention = Int("qa.retention", QaArea, "Keep screenshots", "Default 30 days, range 1–90. Oldest images expire first at 1 GiB.", 30, 1, 90, "days");
}
