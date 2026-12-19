namespace OetLearner.Api.Services.TunableConfig;

/// <summary>
/// AI Command Centre tunables (owner specification v2.1, 12 Nov 2026; owner directive 2026-10-23: every backend knob is editable from
/// the admin panel). One file per area; see <see cref="Tunables"/>. Behaviour-changing switches ship in their safe position.
/// </summary>
public static partial class Tunables
{
    private const string AreaAiCommandCentre = "AI Command Centre";

    public static readonly Tunable<int> AiccJobMaxStepAttempts = Int(
        "aicc.job.max_step_attempts", AreaAiCommandCentre, "Attempts per job step",
        "How many times one job step may be tried before the step and its job are marked failed. A failed job resumes from the failed step; steps already done are never repeated.",
        3, 1, 10, "attempts");

    public static readonly Tunable<int> AiccJobPollSeconds = Int(
        "aicc.job.poll_seconds", AreaAiCommandCentre, "How often the worker looks for requested jobs",
        "The ai-worker checks for jobs an admin asked to run this often while it has nothing to do.",
        10, 3, 300, "seconds");

    public static readonly Tunable<int> AiccJobStaleMinutes = Int(
        "aicc.job.stale_minutes", AreaAiCommandCentre, "Park a job left running after",
        "A job still marked running after this long (for example because the worker restarted) is paused so an admin can resume it from the failed step.",
        120, 10, 1440, "minutes");

    public static readonly Tunable<double> AiccJobDefaultSpendCapUsd = Decimal(
        "aicc.job.default_spend_cap_usd", AreaAiCommandCentre, "Default spend cap per job",
        "A job whose recorded provider cost reaches this many US dollars is stopped as blocked before its next paid step. Default 20. Range 0 to 1000. Set 0 for no cap. A cap set on one job when it is created wins.",
        20, 0, 1000, "USD");

    // Independent review engine (spec section 05)

    public static readonly Tunable<bool> AiccReviewEnabled = Bool(
        "aicc.review.enabled", AreaAiCommandCentre, "Run independent model reviews",
        "Master switch for the paid model reviewers of the AI Command Centre. Off (the shipped default) = a review cannot be started and the review worker idles; deterministic validators and human approval still work. Switching it on lets a Standard or Deep review call the providers you allow below.",
        false);

    public static readonly Tunable<IReadOnlyList<string>> AiccReviewAllowedProviders = Csv(
        "aicc.review.allowed_providers", AreaAiCommandCentre, "Providers the Command Centre may call",
        "Provider codes (comma separated, for example anthropic) that the Command Centre may pin a reviewer, generator or simulator to. A bundle that names any other provider is refused. Empty (the shipped default) = no provider is allowed yet. Add a second provider from a different vendor for Standard and Deep reviews, which need at least two.",
        "");

    public static readonly Tunable<bool> AiccGenerationEnabled = Bool(
        "aicc.generation.enabled", AreaAiCommandCentre, "Run paid content generation",
        "Master switch for the paid generation and simulation calls of the AI Command Centre (case notes, model answers, scenarios, simulated candidates). Off (the shipped default) = nothing is generated; imports, validators, human editing and approval still work. Reviews have their own switch.",
        false);

    public static readonly Tunable<double> AiccDailySpendCapUsd = Decimal(
        "aicc.spend.daily_cap_usd", AreaAiCommandCentre, "Daily spend limit (US dollars)",
        "The most the AI Command Centre may spend on provider calls in one UTC day, by its own ledger (estimates, or the provider's own charge when reported). When it is reached every new generation, simulation and review call is refused until the next day or until you raise it; starting a generation or a review is also refused when today's spend plus its estimate would pass the limit. 0 = no limit. Default 100. Range 0 to 100000. The ledger and the usage report show every call.",
        100, 0, 100000, "USD");

    // Spend controls (owner cost brief, 2 Dec 2026). Dollar limits only: there is no token limit of any kind, and none of these
    //    applies to live candidate marking (Command Centre calls only). ──

    public static readonly Tunable<double> AiccMonthlySpendCapUsd = Decimal(
        "aicc.spend.monthly_cap_usd", AreaAiCommandCentre, "Monthly spend limit (US dollars)",
        "The most the AI Command Centre may spend on provider calls in one UTC calendar month, by its own ledger. A new paid action is refused when the month's recorded spend plus that action's estimate would pass it; the refusal names this limit and the amount already spent. Default 600. Set 0 for no monthly limit. Range 0 to 100000. Live candidate marking is never limited by it.",
        600, 0, 100000, "USD");

    public static readonly Tunable<double> AiccSpendConfirmAboveUsd = Decimal(
        "aicc.spend.confirm_above_usd", AreaAiCommandCentre, "Ask before a paid action above (US dollars)",
        "Starting a generation or a review whose estimated cost is above this amount needs a second click ('This will cost about $X. Continue?'). Default 1.00. Range 0 to 1000; 0 = ask before every paid action that has an estimate above zero.",
        1.00, 0, 1000, "USD");

    public static readonly Tunable<int> AiccSpendEstimateSample = Int(
        "aicc.spend.estimate_sample", AreaAiCommandCentre, "Recent calls or jobs behind a cost estimate",
        "A review estimate averages the cost of this many recent successful review calls of the same reviewer role and model, and a Speaking generation estimate averages this many recent Speaking generation jobs, from the Command Centre ledger. Default 20. Range 3 to 200.",
        20, 3, 200, "calls");

    public static readonly Tunable<double> AiccReviewEstimatedCostPerCallUsd = Decimal(
        "aicc.review.estimated_cost_per_call_usd", AreaAiCommandCentre, "Estimated cost of one reviewer call (US dollars)",
        "Used for the 'Start review' estimate when the ledger has no earlier successful review call of that reviewer role and model to average. Default 0.25. Range 0 to 100. It is an estimate, never a quote.",
        0.25, 0, 100, "USD");

    public static readonly Tunable<double> AiccSpeakingEstimatedCostPerScenarioUsd = Decimal(
        "aicc.speaking.estimated_cost_per_scenario_usd", AreaAiCommandCentre, "Estimated cost of one generated Speaking scenario (US dollars)",
        "Used for the Speaking generation estimate until at least three recent Speaking generation jobs give a real average from the Command Centre ledger. Default 0.50. Range 0 to 1000. It is an estimate, never a quote.",
        0.50, 0, 1000, "USD");

    public static readonly Tunable<bool> AiccReviewFallbackRequiresApproval = Bool(
        "aicc.review.fallback_requires_approval", AreaAiCommandCentre, "Ask before a reviewer's fallback model is used",
        "On (the shipped default) = when a reviewer's first-choice model fails, its fallback model is NOT tried by itself: the reviewer is recorded as failed ('primary reviewer unavailable; fallback not approved'), the review ends degraded and the screen offers 'Run with fallback model' with its estimated cost. Off = the fallback is tried automatically, as before. Either way the ledger records every call a fallback model served.",
        true);

    public static readonly Tunable<bool> AiccWritingPaidCallsAllowed = Bool(
        "aicc.writing.paid_calls_allowed", AreaAiCommandCentre, "Allow paid provider calls for Writing content",
        "The repository's $0 Writing rule forbids paid AI calls for Writing work unless you lift it. Off (the shipped default) = a Writing asset cannot be sent to a model reviewer. Switch it on only as your decision to let the Writing Factory use paid reviewers.",
        false);

    public static readonly Tunable<int> AiccReviewMaxCorrectionLoops = Int(
        "aicc.review.max_correction_loops", AreaAiCommandCentre, "Automatic correction loops",
        "How many times a reviewed version may be corrected and re-reviewed before it is BLOCKED for a person to decide. A bundle's review policy may set its own value from 0 to 3. After this many loops the process stops: there is never an unbounded model-to-model loop.",
        2, 0, 3, "loops");

    public static readonly Tunable<int> AiccReviewMinorFindingsLimit = Int(
        "aicc.review.minor_findings_limit", AreaAiCommandCentre, "Low-priority comments allowed on a PASS",
        "A review with only low-priority comments is PASS WITH MINOR FINDINGS while there are at most this many; more than this needs a revision.",
        5, 0, 50, "comments");

    public static readonly Tunable<int> AiccReviewCallTimeoutSeconds = Int(
        "aicc.review.call_timeout_seconds", AreaAiCommandCentre, "Time one reviewer call may take",
        "A reviewer call that has not answered after this long is cancelled and counted as a failed reviewer (the fallback model, when the bundle names one, is tried next only if 'Ask before a reviewer's fallback model is used' is off or you approved the fallback for that review). On a Claude subscription account the same time is allowed by its server; keep it under the provider HTTP client ceiling (AI core).",
        240, 30, 3600, "seconds");

    public static readonly Tunable<int> AiccReviewStaleMinutes = Int(
        "aicc.review.stale_minutes", AreaAiCommandCentre, "Stop a stuck review after",
        "A review run still marked running after this long (for example because the worker restarted) is stopped and its version is BLOCKED, never left looking busy.",
        120, 5, 720, "minutes");

    public static readonly Tunable<int> AiccReviewPollSeconds = Int(
        "aicc.review.poll_seconds", AreaAiCommandCentre, "How often the worker looks for queued reviews",
        "The ai-worker checks for queued reviews this often while it has nothing to do.",
        15, 5, 300, "seconds");

    public static readonly Tunable<int> AiccReviewParallelRuns = Int(
        "aicc.review.parallel_runs", AreaAiCommandCentre, "Reviews run at the same time",
        "How many queued reviews the ai-worker runs at once (oldest first). A batch of 50 items is worked through this many at a time, so providers are never flooded. 1 = one after another. Applies on the worker's next cycle.",
        2, 1, 4, "reviews");

    public static readonly Tunable<int> AiccBulkMaxItems = Int(
        "aicc.bulk.max_items", AreaAiCommandCentre, "Most items in one bulk upload",
        "The largest number of Speaking cards or Writing tasks one bulk-upload batch may hold. A larger upload is refused before anything is created.",
        50, 1, 200, "items");

    public static readonly Tunable<int> AiccBulkMaxFileMb = Int(
        "aicc.bulk.max_file_mb", AreaAiCommandCentre, "Largest bulk-upload file",
        "The largest single file the bulk upload reads. A larger file is reported as failed; the other files are still imported.",
        5, 1, 50, "MB");

    public static readonly Tunable<double> AiccBulkConvertEstimateUsd = Decimal(
        "aicc.bulk.convert_estimate_usd", AreaAiCommandCentre, "Estimated cost of converting one Word or PDF file (US dollars)",
        "Shown before 'Convert documents' and used for the spend confirmation and the daily limit: one model call (plus the repair calls aicc.wr.max_repair_calls allows) turns one uploaded Word, PDF or text file into a factory item. The ledger records the real cost (measured 8 Dec 2026: Writing about 0.44, Speaking about 0.13). Default 0.50, range 0 to 5.",
        0.50, 0, 5, "USD");

    // Anthropic Message Batches (owner audit round 2, 2 Dec 2026). Off by default: nothing is batched until an admin switches it on.

    public static readonly Tunable<bool> AiccBatchEnabled = Bool(
        "aicc.batch.enabled", AreaAiCommandCentre, "Offer 'Run as batch' (about half price, up to 24 h)",
        "Off (the shipped default) = every Command Centre call runs immediately, as before. On = a generation job or a review started with 'Run as batch' sends its calls to the anthropic API row as Anthropic Message Batches: about half price, but each answer can take up to 24 hours. Calls to any other provider still run normally and the cost ledger says why.",
        false);

    public static readonly Tunable<double> AiccBatchDiscountPercent = Decimal(
        "aicc.batch.discount_percent", AreaAiCommandCentre, "Batch price discount used in estimates",
        "How much cheaper a batched call is than a normal call, in percent, for the estimate and the platform's recorded cost of a batched call. Default 50 (Anthropic's published batch price). Range 0 to 90.",
        50, 0, 90, "%");

    public static readonly Tunable<int> AiccBatchPollSeconds = Int(
        "aicc.batch.poll_seconds", AreaAiCommandCentre, "How often a waiting batch is checked",
        "While a batched call waits for its answer, the worker asks Anthropic for the batch status this often and keeps the job or review marked alive. Keep it well under 'Stop a stuck review after' and 'Park a job left running after'. Default 60, range 15 to 600.",
        60, 15, 600, "seconds");

    public static readonly Tunable<int> AiccBatchMaxWaitHours = Int(
        "aicc.batch.max_wait_hours", AreaAiCommandCentre, "Give up on a batch after",
        "A batched call with no answer after this long is cancelled and the step or reviewer fails with the reason 'the batch did not finish in time'. Default 24 (Anthropic's own limit), range 1 to 24.",
        24, 1, 24, "hours");

    // Light-model routing (owner audit round 2). Blank model = off, so the default is today's behaviour.

    public static readonly Tunable<string> AiccRoutingLightModel = Text(
        "aicc.routing.light_model", AreaAiCommandCentre, "Light model for simple Command Centre work",
        "A cheaper model id (for example claude-haiku-5-5) used for the operations listed in 'Operations that use the light model'. Blank (the shipped default) = off: every call uses the model its bundle names. Independent reviewers never use it unless 'Reviewers may use the light model' is on.",
        "");

    public static readonly Tunable<string> AiccRoutingLightProvider = Text(
        "aicc.routing.light_provider", AreaAiCommandCentre, "Provider for the light model",
        "The provider row that serves the light model (it must be in 'Providers the Command Centre may call'). Blank (the shipped default) = the same provider the call would have used.",
        "");

    public static readonly Tunable<IReadOnlyList<string>> AiccRoutingLightOperations = Csv(
        "aicc.routing.light_operations", AreaAiCommandCentre, "Operations that use the light model",
        "Comma-separated operation names that switch to the light model, for example generation_step, edit, simulation, classification. Blank (the shipped default) = none. The cost ledger records the model that was asked for on every switched call.",
        "");

    public static readonly Tunable<bool> AiccRoutingAllowReviewers = Bool(
        "aicc.routing.allow_reviewers", AreaAiCommandCentre, "Reviewers may use the light model",
        "Off (the shipped default) = independent reviewer roles always use the model their bundle names, never the light model. On = a review call whose operation is listed may use it too.",
        false);

    // Funding and fallback (owner brief 5 Dec 2026, A-01)

    public static readonly Tunable<bool> AiccRequireVerifiedFunding = Bool(
        "aicc.billing.require_verified_funding", AreaAiCommandCentre, "Pause paid calls whose funding is not verified",
        "On (the shipped default) = before every paid Command Centre call the platform reads what funds the provider (the API credit grants recorded for it). A call runs by itself only on a provider with a recorded API credit grant that has credit left. On a provider with no grant on record (unverified), a spent or expired grant (paid API usage) or a subscription account, the call is refused before anything is sent, unless the provider is on the authorised list below. Off = calls run whatever the funding reading, as before; the ledger still records the funding of each call.",
        true);

    public static readonly Tunable<IReadOnlyList<string>> AiccFundingAuthorisedProviders = Csv(
        "aicc.billing.authorised_providers", AreaAiCommandCentre, "Providers authorised without verified API credit",
        "Provider codes (comma separated) the owner authorises to run Command Centre calls when their funding is NOT verified as API credit: paid API usage, no credit grant on record, or a subscription account. Add a subscription account only where its vendor permits this use. Empty (the shipped default) = none: such calls pause until a credit grant is recorded or the provider is added here.",
        "");

    public static readonly Tunable<bool> AiccAllowProviderFallback = Bool(
        "aicc.routing.allow_provider_fallback", AreaAiCommandCentre, "Let a failed call move to its fallback provider",
        "Off (the shipped default) = a Speaking, simulation or Foundations call that fails on its first provider stops there with the error; the fallback provider named in the bundle is not tried. On = the fallback is tried, and the ledger marks the call as served by a fallback, with the provider that failed and why. Reviewer fallbacks keep their own approval setting (Ask before a reviewer's fallback model is used).",
        false);

    public static readonly Tunable<string> AiccReadingSolverProvider = Text(
        "aicc.reading.solver_provider", AreaAiCommandCentre, "Reading and Listening factories: provider of the no-key solver",
        "Provider code that answers a new Reading paper without seeing its key. It must be a different model family from the writer and never a Claude provider, and it must be on the allowed providers list. Default gemini-text.",
        "gemini-text");

    public static readonly Tunable<string> AiccReadingSolverModel = Text(
        "aicc.reading.solver_model", AreaAiCommandCentre, "Reading and Listening factories: model of the no-key solver",
        "Model id used on the solver provider. Default gemini-3.5-flash.",
        "gemini-3.5-flash");

    public static readonly Tunable<int> AiccReadingMaxOutputTokens = Int(
        "aicc.reading.max_output_tokens", AreaAiCommandCentre, "Reading and Listening factories: writer output ceiling",
        "The max_tokens sent on a Reading Factory writer call that thinks (thinking tokens count against it). A reply that does not fit is cut and the step fails. Default 128000, the Claude 5 output maximum.",
        128000, 16000, 200000, "tokens");

    public static readonly Tunable<bool> AiccListeningAudioEnabled = Bool(
        "aicc.listening.audio_enabled", AreaAiCommandCentre, "Listening factory: paid audio production",
        "Lets an admin turn a Listening draft into audio with ElevenLabs, which costs money. Off (the shipped default) = no audio is produced and no call is made; drafts and estimates still work.",
        false);

    public static readonly Tunable<int> AiccListeningAudioMaxChars = Int(
        "aicc.listening.audio_max_chars", AreaAiCommandCentre, "Listening factory: absolute ceiling on any programme voiced",
        "A production run, sample or full, whose narrator lines and scripts are longer than this many characters is refused before anything is sent. It applies on top of the sample and full ceilings below: the lower limit wins (default 80000, 1000 to 300000).",
        80000, 1000, 300000, "characters");

    public static readonly Tunable<int> AiccListeningAudioSampleMaxChars = Int(
        "aicc.listening.audio_sample_max_chars", AreaAiCommandCentre, "Listening factory: sample character budget",
        "Shared across sample jobs and retakes. Unconfirmed calls count toward the budget. Default 20000. Range 1000 to 300000.",
        20000, 1000, 300000, "characters");

    public static readonly Tunable<int> AiccListeningAudioFullMaxChars = Int(
        "aicc.listening.audio_full_max_chars", AreaAiCommandCentre, "Listening factory: full recording character budget",
        "Shared across full recordings and retakes. Unconfirmed calls count toward the budget. Default 45000. Range 1000 to 300000.",
        45000, 1000, 300000, "characters");

    public static readonly Tunable<int> AiccListeningAudioEncodeTimeoutSeconds = Int(
        "aicc.listening.audio_encode_timeout_seconds", AreaAiCommandCentre, "Listening factory: time limit for each audio encode",
        "How long one ffmpeg pass over the whole programme may run before the step fails and can be resumed (default 600, 60 to 3600).",
        600, 60, 3600, "seconds");

    public static readonly Tunable<string> AiccListeningAudioDialogueModel = Text(
        "aicc.listening.audio_dialogue_model", AreaAiCommandCentre, "Listening factory: conversation voice model",
        "The ElevenLabs model that voices each extract as one conversation between its speakers (default eleven_v3). The cast and programme sheet may name another.",
        "eleven_v3");

    public static readonly Tunable<int> AiccListeningAudioSectionChars = Int(
        "aicc.listening.audio_section_chars", AreaAiCommandCentre, "Listening factory: characters per conversation request",
        "An extract is voiced in as few conversation requests as fit under this length, split only between turns (default 1900, 500 to 2000, the provider's recommended maximum).",
        1900, 500, 2000, "characters");

    public static readonly Tunable<int> AiccRdPatternRun = Int(
        "aicc.reading.pattern_run", AreaAiCommandCentre, "Factory answer-pattern alert: same letter in a row",
        "A Reading or Listening draft is held for the editor when the same key letter appears this many times in a row (default 3, 2 to 10). Alerts never change a key.",
        3, 2, 10, "questions");

    public static readonly Tunable<int> AiccRdRepeatedKeys = Int(
        "aicc.reading.repeated_keys", AreaAiCommandCentre, "Repeated answer sequence within a part",
        "Flag two non-overlapping runs of the same answers in Part B or C for editorial review. Default 4 letters. Choose 3 to 6.",
        4, 3, 6, "letters");

    public static readonly Tunable<int> AiccRdSharedKeys = Int(
        "aicc.reading.shared_keys", AreaAiCommandCentre, "Shared answer sequence across papers",
        "Flag a matching run in Parts B and C even when it starts at different positions. Default 5 letters. Choose 3 to 5.",
        5, 3, 5, "letters");

    public static readonly Tunable<int> AiccRdMechanismLimit = Int(
        "aicc.listening.mechanism_limit", AreaAiCommandCentre, "Listening questions using the same mechanism",
        "Flag more than this many uses across Parts B and C. Default 2 questions. Choose 1 or 2.",
        2, 1, 2, "questions");

    public static readonly Tunable<int> AiccRdPatternRepeat = Int(
        "aicc.reading.pattern_repeat", AreaAiCommandCentre, "Factory answer-pattern alert: one letter in a block",
        "A draft is held when one key letter is used this many times within one block of questions (default 4, 2 to 20).",
        4, 2, 20, "questions");

    public static readonly Tunable<double> AiccRdPatternTellShare = Decimal(
        "aicc.reading.pattern_tell_share", AreaAiCommandCentre, "Factory answer-pattern alert: share of questions",
        "A draft is held when the key stands out the same way (longest, shortest, most or fewest words shared with the text, evidence first or last) in more than this share of the questions (default 0.5, 0.2 to 1).",
        0.5, 0.2, 1, "share");

    public static readonly Tunable<int> AiccRdPatternCopiedWords = Int(
        "aicc.reading.pattern_copied_words", AreaAiCommandCentre, "Factory answer-pattern alert: copied words",
        "A question is listed when its key repeats this many words in a row from the text (default 5, 3 to 20).",
        5, 3, 20, "words");

    public static readonly Tunable<int> AiccListeningAudioRequestTimeoutSeconds = Int(
        "aicc.listening.audio_request_timeout_seconds", AreaAiCommandCentre, "Listening factory: wait for one conversation request",
        "How long one paid conversation request may take before it is abandoned (default 420, 60 to 900). Keep it generous: an abandoned request can still be billed.",
        420, 60, 900, "seconds");

    public static readonly Tunable<string> AiccRdTextLimits = Text(
        "aicc.reading.text_limits", AreaAiCommandCentre, "Reading factory: extract and long-text limits",
        "Six numbers: Part B words from and to, Part C words from and to, Part C paragraphs from and to (default 100-150, 700-850, 6-8). A text outside them is held for the editor.",
        "100-150, 700-850, 6-8");

    public static readonly Tunable<string> AiccRdPartATemplate = Text(
        "aicc.reading.part_a_template", AreaAiCommandCentre, "Reading factory: Part A item template",
        "Three numbers: matching, short-answer and sentence-completion questions in Part A (default 7-7-6). Another split is held for a person to verify.",
        "7-7-6");
}
