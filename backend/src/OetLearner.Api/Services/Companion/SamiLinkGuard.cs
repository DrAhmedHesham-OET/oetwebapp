using System.Text.Json;
using System.Text.RegularExpressions;

namespace OetLearner.Api.Services.Companion;

// ── Model-independent link guard (owner order, 15 Oct 2026) ──────────────────────────────────────────
//
// Sami's navigation is a closed vocabulary: the model names a registry id and the SERVER builds the link
// (CompanionDestinationRegistry). Nothing stopped the model from typing a URL in free text, though, and one
// of the two candidate models did — invented domains such as app.oetpractice.co.uk or a web-app path that
// does not exist. The deterministic path never carries that risk; the model path did.
//
// This file is the rule that makes it impossible for a candidate to see such a link, whichever model is
// primary or fallback and whatever it was asked:
//
//   * SamiLinkSplitter  cuts a STREAMED answer into plain text and link candidates (markdown links, bare
//     URLs, scheme-less domains), holding back only the few characters that might still grow into a link.
//   * SamiLinkVerifier  decides each candidate against the verified sources of the turn — the URLs that the
//     turn's tool results returned and the destination registry (entitlement re-checked for this learner) —
//     and renders what the candidate is allowed to read: the verified route, or the label with a plain
//     "I can't verify that page" note. An unverified URL is never shown.
//
// Applies to the candidate (learner) surface. The admin assistant is the operator's own tool and is exempt.

/// <summary>One slice of an answer: plain text, or a link candidate that must be verified before it is shown.</summary>
internal readonly record struct SamiLinkPiece(string Text, string? Label = null, string? Target = null)
{
    /// <summary>True for a link candidate.</summary>
    public bool IsLink => Target is not null;

    /// <summary>True when written as a markdown link or image, <c>[label](target)</c>.</summary>
    public bool IsMarkdown => IsLink && Label is not null;

    /// <summary>True for a markdown image, <c>![alt](target)</c>.</summary>
    public bool IsImage => IsMarkdown && Text.StartsWith('!');
}

/// <summary>
/// Splits a streamed answer into text and link candidates. One instance per model round.
///
/// <para>
/// Candidates are found with one pattern over the text, never by walking tokens, so a link cannot hide behind
/// punctuation ("see:evil.com") or a dash. What a stream cannot know yet is held back: an unfinished markdown
/// link, and the trailing run of non-space characters (it may still grow into an address). Everything before
/// that point is final, so a streamed answer is guarded exactly like the same text received whole.
/// </para>
/// </summary>
internal sealed class SamiLinkSplitter
{
    private const int MaxLabelChars = 240;
    private const int MaxTargetChars = 700;

    /// <summary>A held tail longer than this is released: it is not going to be an address.</summary>
    private const int MaxHold = 1500;

    private const string Tlds =
        "com|org|net|io|app|co|uk|edu|gov|ai|dev|info|me|pro|us|eg|ae|sa|ca|au|nz|in|tv|ly|xyz|site|online";

    /// <summary>Anchored: is this whole string a scheme-less web address.</summary>
    internal static readonly Regex BareDomain = new(
        @"^(?:[a-z0-9](?:[a-z0-9-]*[a-z0-9])?\.)+(?:" + Tlds + @")(?::\d{2,5})?(?:/\S*)?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(100));

    // 1. a markdown link or image, 2. an http(s):// or www. address, 3. a scheme-less domain with a known TLD.
    private static readonly Regex Candidates = new(
        @"(?<md>!?\[(?<label>[^\]\n]{0,240})\]\((?<target>[^)\n]{1,700})\))"
        + @"|(?<url>(?<![\p{L}\p{N}])(?:https?://|www\.)[^\s)\]>""<]+)"
        + @"|(?<dom>(?<![\p{L}\p{N}@._/\-])(?:[a-z0-9](?:[a-z0-9\-]*[a-z0-9])?\.)+(?:" + Tlds
        + @")(?::\d{2,5})?(?:/[^\s)\]>""<]*)?(?![\p{L}\p{N}@_\-]))",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(250));

    private string pending = string.Empty;

    /// <summary>Adds streamed text; returns the pieces that can no longer change.</summary>
    public List<SamiLinkPiece> Push(string? delta)
    {
        if (!string.IsNullOrEmpty(delta)) pending += delta;
        return Drain(final: false);
    }

    /// <summary>Ends the stream; returns whatever was held back.</summary>
    public List<SamiLinkPiece> Flush() => Drain(final: true);

    /// <summary>Splits a complete text (no streaming).</summary>
    internal static List<SamiLinkPiece> SplitAll(string? text) => Split(text ?? string.Empty);

    private List<SamiLinkPiece> Drain(bool final)
    {
        var s = pending;
        var limit = s.Length;
        if (!final)
        {
            var hold = HoldFrom(s);
            if (hold >= 0 && s.Length - hold <= MaxHold) limit = hold;
        }

        var pieces = Split(s[..limit]);
        pending = s[limit..];
        return pieces;
    }

    /// <summary>Index from which the buffer must wait for more text, or -1 when all of it is final.</summary>
    private static int HoldFrom(string s)
    {
        var hold = -1;

        // An unfinished markdown link: "[label", "[label]" or "[label](target".
        var open = s.LastIndexOf('[');
        if (open >= 0)
        {
            var close = -1;
            for (var j = open + 1; j < s.Length && j - open <= MaxLabelChars + 1; j++)
            {
                if (s[j] == '\n')
                {
                    close = -2;
                    break;
                }

                if (s[j] == ']')
                {
                    close = j;
                    break;
                }
            }

            if (close == -1)
            {
                if (s.Length - open <= MaxLabelChars + 1) hold = open;
            }
            else if (close >= 0)
            {
                if (close == s.Length - 1)
                {
                    hold = open;
                }
                else if (s[close + 1] == '(')
                {
                    var end = -1;
                    for (var j = close + 2; j < s.Length && j - close <= MaxTargetChars + 2; j++)
                    {
                        if (s[j] == '\n')
                        {
                            end = -2;
                            break;
                        }

                        if (s[j] == ')')
                        {
                            end = j;
                            break;
                        }
                    }

                    if (end == -1 && s.Length - close <= MaxTargetChars + 2) hold = open;
                }
            }

            // A markdown image carries its "!" with it.
            if (hold > 0 && s[hold - 1] == '!') hold--;
        }

        // The trailing run of non-space characters may still grow into an address.
        var runStart = s.Length;
        while (runStart > 0
               && !char.IsWhiteSpace(s[runStart - 1])
               && s[runStart - 1] is not (')' or ']' or '>' or '"' or '<'))
        {
            runStart--;
        }

        if (runStart < s.Length) hold = hold < 0 ? runStart : Math.Min(hold, runStart);
        return hold;
    }

    private static List<SamiLinkPiece> Split(string text)
    {
        var pieces = new List<SamiLinkPiece>();
        if (text.Length == 0) return pieces;

        try
        {
            var at = 0;
            foreach (Match match in Candidates.Matches(text))
            {
                if (match.Index > at) pieces.Add(new SamiLinkPiece(text.Substring(at, match.Index - at)));
                at = match.Index + match.Length;

                if (match.Groups["md"].Success)
                {
                    pieces.Add(new SamiLinkPiece(
                        match.Value, match.Groups["label"].Value, match.Groups["target"].Value.Trim()));
                    continue;
                }

                var raw = match.Value;
                var trimmed = raw.TrimEnd('.', ',', ';', ':', '!', '?', '*', '\'', '`', '"');
                if (trimmed.Length == 0)
                {
                    pieces.Add(new SamiLinkPiece(raw));
                    continue;
                }

                pieces.Add(new SamiLinkPiece(trimmed, null, trimmed));
                if (trimmed.Length < raw.Length) pieces.Add(new SamiLinkPiece(raw[trimmed.Length..]));
            }

            if (at < text.Length) pieces.Add(new SamiLinkPiece(text[at..]));
            return pieces;
        }
        catch (RegexMatchTimeoutException)
        {
            // Fail closed: a chunk the pattern could not judge is never shown.
            return [new SamiLinkPiece(text, null, "about:blocked")];
        }
    }
}

/// <summary>The verdict on one link candidate.</summary>
internal sealed record SamiLinkDecision(bool Allowed, string? Url, string Reason);

/// <summary>
/// Verifies link candidates for ONE learner turn. A link is shown only when it is (a) a URL a tool result of
/// this turn returned, (b) a route of the verified destination registry that THIS learner may open (an
/// invented host with a real path is rewritten to the registry's own URL), or (c) the OET root site. Anything
/// else is replaced by a plain note — the model's URL never reaches the candidate.
/// </summary>
internal sealed class SamiLinkVerifier
{
    private static readonly Regex UrlInText = new(
        @"https?://[^\s""'<>\\)\]]+",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(200));

    private static readonly HashSet<string> OfficialRoots = new(StringComparer.OrdinalIgnoreCase)
    {
        "oet.com", "www.oet.com",
    };

    private readonly string? webBase;
    private readonly string? webHost;
    private readonly ICompanionDestinationRegistry? registry;
    private readonly CompanionTurnContext? context;
    private readonly bool arabic;
    private readonly HashSet<string> toolUrls = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> toolPaths = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, SamiLinkDecision> cache = new(StringComparer.Ordinal);

    public SamiLinkVerifier(
        string? webBaseUrl,
        ICompanionDestinationRegistry? registry,
        CompanionTurnContext? context,
        string? userMessage)
    {
        if (!string.IsNullOrWhiteSpace(webBaseUrl)
            && Uri.TryCreate(webBaseUrl, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp))
        {
            webBase = uri.GetLeftPart(UriPartial.Authority);
            webHost = uri.Host.ToLowerInvariant();
        }

        this.registry = registry;
        this.context = context;
        arabic = IsArabic(userMessage);
    }

    /// <summary>Link candidates seen / refused / rewritten this turn.</summary>
    public int Checked { get; private set; }

    public int Blocked { get; private set; }
    public int Rewritten { get; private set; }

    /// <summary>The first few refused targets, for the audit row (never shown to the candidate).</summary>
    public List<string> BlockedTargets { get; } = new();

    public static SamiLinkVerifier Create(IServiceProvider services, CompanionTurnContext? context, string? userMessage)
    {
        string? webBase = null;
        try
        {
            webBase = services.GetService<PlatformLinkService>()?.BuildWebUrl("/");
        }
        catch (Exception)
        {
            // Platform settings not initialised: only tool URLs can be verified then.
        }

        return new SamiLinkVerifier(webBase, services.GetService<ICompanionDestinationRegistry>(), context, userMessage);
    }

    /// <summary>Records every URL a tool result carried: those are server-built and verified.</summary>
    public void NoteToolResult(string? resultJson)
    {
        if (string.IsNullOrWhiteSpace(resultJson)) return;
        try
        {
            using var doc = JsonDocument.Parse(resultJson);
            Walk(doc.RootElement, 0);
        }
        catch (JsonException)
        {
            // Not JSON: nothing to harvest.
        }
    }

    private void Walk(JsonElement element, int depth)
    {
        if (depth > 12) return;
        switch (element.ValueKind)
        {
            case JsonValueKind.String:
                var text = element.GetString();
                if (!string.IsNullOrEmpty(text) && text.Contains("http", StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        foreach (Match match in UrlInText.Matches(text))
                        {
                            NoteToolUrl(match.Value.TrimEnd('.', ',', ';', ':', '!', '?'));
                        }
                    }
                    catch (RegexMatchTimeoutException)
                    {
                    }
                }

                break;

            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject()) Walk(property.Value, depth + 1);
                break;

            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray()) Walk(item, depth + 1);
                break;
        }
    }

    private void NoteToolUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return;
        toolUrls.Add(NormalizeUrl(uri));
        if (webHost is not null && IsPlatformHost(uri.Host.ToLowerInvariant()))
        {
            toolPaths.Add(NormalizePath(uri.AbsolutePath) + uri.Query.ToLowerInvariant());
        }
    }

    /// <summary>What a candidate is shown for a piece: the text itself, the verified link, or a plain note.</summary>
    public async Task<string> RenderAsync(SamiLinkPiece piece, CancellationToken ct)
    {
        if (!piece.IsLink) return piece.Text;

        Checked++;
        var decision = await DecideAsync(piece.Target!, piece.Label, ct);

        if (decision.Allowed)
        {
            if (!string.Equals(decision.Url, piece.Target, StringComparison.Ordinal)) Rewritten++;
            if (piece.IsMarkdown)
            {
                var link = $"[{piece.Label}]({decision.Url})";
                return piece.IsImage ? "!" + link : link;
            }

            return decision.Url!;
        }

        Blocked++;
        if (BlockedTargets.Count < 20) BlockedTargets.Add(Truncate(piece.Target!, 200));

        var note = NoteFor(decision.Reason);
        if (piece.IsMarkdown)
        {
            var label = (piece.Label ?? string.Empty).Trim();
            return label.Length == 0 || LooksLikeAddress(label) ? note : $"{label} {note}";
        }

        return note;
    }

    /// <summary>Renders several pieces in order.</summary>
    public async Task<List<string>> RenderAllAsync(IEnumerable<SamiLinkPiece> pieces, CancellationToken ct)
    {
        var rendered = new List<string>();
        foreach (var piece in pieces)
        {
            var text = await RenderAsync(piece, ct);
            if (text.Length > 0) rendered.Add(text);
        }

        return rendered;
    }

    /// <summary>The whole text of a finished answer, guarded (used for stored text and the self-check).</summary>
    public async Task<string> GuardAsync(string? text, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        var parts = await RenderAllAsync(SamiLinkSplitter.SplitAll(text), ct);
        return string.Concat(parts);
    }

    public Task<SamiLinkDecision> DecideAsync(string rawTarget, string? label, CancellationToken ct)
    {
        var key = rawTarget + "\u001f" + (label ?? string.Empty);
        if (cache.TryGetValue(key, out var hit)) return Task.FromResult(hit);
        return DecideAndCacheAsync(key, rawTarget, label, ct);
    }

    private async Task<SamiLinkDecision> DecideAndCacheAsync(string key, string rawTarget, string? label, CancellationToken ct)
    {
        SamiLinkDecision decision;
        try
        {
            decision = await DecideCoreAsync(rawTarget, label, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Fail closed: a link that cannot be verified is not shown.
            decision = Block("verifier_error");
        }

        cache[key] = decision;
        return decision;
    }

    private async Task<SamiLinkDecision> DecideCoreAsync(string rawTarget, string? label, CancellationToken ct)
    {
        var target = (rawTarget ?? string.Empty).Trim();
        if (target.Length > 2 && target[0] == '<' && target[^1] == '>') target = target[1..^1].Trim();

        // Markdown allows a title after the address: [x](https://a.b "title").
        var space = target.IndexOfAny([' ', '\t']);
        if (space > 0) target = target[..space];

        if (target.Length == 0) return Block("empty");
        if (target[0] == '#') return Allow(target);

        if (target.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
        {
            return MailtoAllowed(target) ? Allow(target) : Block("foreign_mailto");
        }

        string? absolute = null;
        string? relativePath = null;
        if (target.StartsWith("//", StringComparison.Ordinal)) absolute = "https:" + target;
        else if (target[0] == '/') relativePath = target;
        else if (target.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
                 || target.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) absolute = target;
        else if (target.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) absolute = "https://" + target;
        else if (target.Contains('.') && !target.Contains(':') && SamiLinkSplitter.BareDomain.IsMatch(target)) absolute = "https://" + target;
        else return Block("unrecognised_target");

        if (relativePath is not null)
        {
            var queryAt = relativePath.IndexOfAny(['?', '#']);
            var path = queryAt >= 0 ? relativePath[..queryAt] : relativePath;
            var query = queryAt >= 0 && relativePath[queryAt] == '?' ? relativePath[queryAt..] : string.Empty;
            var hash = query.IndexOf('#');
            if (hash >= 0) query = query[..hash];
            return await DecidePathAsync(path, query, label, ct);
        }

        if (!Uri.TryCreate(absolute, UriKind.Absolute, out var uri)) return Block("malformed");

        var host = uri.Host.ToLowerInvariant();
        if (toolUrls.Contains(NormalizeUrl(uri))) return Allow(target);

        if (webHost is not null && IsPlatformHost(host))
        {
            return await DecidePathAsync(uri.AbsolutePath, uri.Query, label, ct);
        }

        if (OfficialRoots.Contains(host) && (uri.AbsolutePath is "" or "/")) return Allow(target);

        // A host that imitates this platform (it has "oet" in it) but is not it: the path may still be a real
        // route of ours, in which case the candidate gets OUR address for it, never the imitation.
        if (host.Contains("oet", StringComparison.Ordinal))
        {
            return await DecidePathAsync(uri.AbsolutePath, uri.Query, label, ct);
        }

        // Not our host. If the label names one of OUR places ("Open Reading practice"), the learner gets our own
        // verified, entitlement-checked address for it; the foreign address itself is never shown. Otherwise it
        // is removed.
        foreach (var destination in CandidatesForTitle(label))
        {
            var viaLabel = await TryOpenAsync(destination, null, ct);
            if (viaLabel.Allowed) return viaLabel;
        }

        return Block("foreign_host");
    }

    private async Task<SamiLinkDecision> DecidePathAsync(string rawPath, string query, string? label, CancellationToken ct)
    {
        var path = NormalizePath(rawPath);
        var queryLower = (query ?? string.Empty).ToLowerInvariant();

        // A route a tool returned this turn (it may carry an id the registry cannot list).
        if (webBase is not null && (toolPaths.Contains(path + queryLower) || toolPaths.Contains(path)))
        {
            return Allow(webBase + path + query);
        }

        var candidates = CandidatesForPath(path, queryLower);
        SamiLinkDecision? refusal = null;

        foreach (var destination in candidates)
        {
            var resolved = await TryOpenAsync(destination, path, ct);
            if (resolved.Allowed) return resolved;
            refusal ??= resolved;
        }

        if (refusal is not null) return refusal;

        // No route has this path. A label that is exactly a destination's title names the place.
        var byTitle = CandidatesForTitle(label);
        foreach (var destination in byTitle)
        {
            var resolved = await TryOpenAsync(destination, null, ct);
            if (resolved.Allowed) return resolved;
            refusal ??= resolved;
        }

        return refusal ?? Block("unknown_path");
    }

    private async Task<SamiLinkDecision> TryOpenAsync(CompanionDestination destination, string? requestedPath, CancellationToken ct)
    {
        if (registry is null || context is null)
        {
            // No learner context: the route is real, its entitlement is unchecked here.
            var path = requestedPath ?? PathOnly(destination.Path);
            if (webBase is null || path.Contains('{')) return Block("no_platform_base");
            return Allow(webBase + path);
        }

        var resolution = await registry.ResolveAsync(destination.Id, context, ct);
        if (resolution.Allowed && !string.IsNullOrWhiteSpace(resolution.Url))
        {
            return Allow(resolution.Url!);
        }

        return Block(string.IsNullOrWhiteSpace(resolution.Reason) ? "not_allowed" : resolution.Reason);
    }

    private static List<CompanionDestination> CandidatesForPath(string path, string queryLower)
    {
        var matches = new List<(CompanionDestination Destination, int Rank)>();
        foreach (var destination in CompanionDestinationRegistry.CatalogForIndexing)
        {
            if (destination.Unmapped || destination.SupersededById is not null) continue;

            var full = destination.Path.ToLowerInvariant();
            var only = NormalizePath(PathOnly(full));

            var matched = false;
            var placeholder = only.IndexOf("{plancode}", StringComparison.Ordinal);
            if (placeholder >= 0)
            {
                var prefix = only[..placeholder];
                matched = path.Length > prefix.Length
                    && path.StartsWith(prefix, StringComparison.Ordinal)
                    && path.IndexOf('/', prefix.Length) < 0;
            }
            else
            {
                matched = string.Equals(only, path, StringComparison.Ordinal);
            }

            if (!matched) continue;

            // The destination whose own query string equals the requested one is the exact page.
            var destinationQuery = full.Contains('?') ? full[full.IndexOf('?')..] : string.Empty;
            matches.Add((destination, string.Equals(destinationQuery, queryLower, StringComparison.Ordinal) ? 0 : 1));
        }

        return matches.OrderBy(m => m.Rank).Select(m => m.Destination).Take(6).ToList();
    }

    // Verbs a label puts in front of the place it names ("Open Reading practice", "Start a writing task").
    private static readonly string[] ActionPrefixes =
    [
        "open ", "start ", "begin ", "go to ", "see ", "view ", "visit ", "click ", "tap ",
        "افتح ", "ابدأ ", "اذهب إلى ", "اذهب الى ", "اذهب ", "شوف ",
    ];

    private static string StripActionPrefix(string? label)
    {
        var text = (label ?? string.Empty).Trim();
        var again = true;
        while (again)
        {
            again = false;
            foreach (var prefix in ActionPrefixes)
            {
                if (text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && text.Length > prefix.Length)
                {
                    text = text[prefix.Length..].TrimStart();
                    again = true;
                    break;
                }
            }
        }

        return text;
    }

    private static List<CompanionDestination> CandidatesForTitle(string? label)
    {
        var wanted = NormalizeTitle(StripActionPrefix(label));
        if (wanted.Length < 4) return new List<CompanionDestination>();

        var live = CompanionDestinationRegistry.CatalogForIndexing
            .Where(d => !d.Unmapped && d.SupersededById is null)
            .ToList();

        // A label that is exactly a destination's title names the place (verbs in front are ignored). Failing
        // that, a label of real length that sits inside one title ("Reading practice" in "Reading practice hub")
        // names the closest, shortest-titled place. Entitlement is still checked on whatever is picked.
        var exact = live.Where(d => NormalizeTitle(d.Title) == wanted).Take(4).ToList();
        if (exact.Count > 0 || wanted.Length < 8) return exact;

        return live
            .Where(d => NormalizeTitle(d.Title).Contains(wanted, StringComparison.Ordinal))
            .OrderBy(d => d.Title.Length)
            .Take(2)
            .ToList();
    }

    private bool MailtoAllowed(string target)
    {
        if (webHost is null) return false;
        var address = target["mailto:".Length..];
        var at = address.LastIndexOf('@');
        if (at < 0) return false;

        var domain = address[(at + 1)..].Split('?', '&')[0].ToLowerInvariant();
        var dot = webHost.IndexOf('.');
        var registrable = dot >= 0 ? webHost[(dot + 1)..] : webHost;
        return domain == webHost || domain == registrable || domain.EndsWith("." + registrable, StringComparison.Ordinal);
    }

    private bool IsPlatformHost(string host) =>
        webHost is not null && (host == webHost || host == "www." + webHost);

    private static SamiLinkDecision Allow(string url) => new(true, url, "verified");

    private static SamiLinkDecision Block(string reason) => new(false, null, reason);

    private string NoteFor(string reason)
    {
        var entitlement = reason is "module_not_entitled" or "access_expired" or "wrong_profession";
        var unavailable = reason is "surface_disabled" or "route_unverified" or "not_allowed";
        var exam = reason is "exam_in_progress";

        if (arabic)
        {
            if (entitlement) return "(هذه الصفحة غير متاحة في باقتك الحالية)";
            if (exam) return "(أنت داخل اختبار حاليًا، لذلك لا أستطيع فتح هذه الصفحة الآن)";
            if (unavailable) return "(هذه الصفحة غير متاحة حاليًا)";
            return "(لم أتمكن من التحقق من هذا الرابط، لذلك حذفته. اطلب مني وسأفتح لك الصفحة الصحيحة)";
        }

        if (entitlement) return "(that page isn't available on your current package)";
        if (exam) return "(you're in an exam, so I can't open that page now)";
        if (unavailable) return "(that page isn't available right now)";
        return "(I couldn't verify that link, so I've left it out. Ask me and I'll open the verified page)";
    }

    private static bool LooksLikeAddress(string label) =>
        label.Contains("://", StringComparison.Ordinal)
        || label.StartsWith("www.", StringComparison.OrdinalIgnoreCase)
        || (label.Contains('.') && !label.Contains(' ') && SamiLinkSplitter.BareDomain.IsMatch(label));

    private static string NormalizeUrl(Uri uri) =>
        (uri.Scheme + "://" + uri.Host + NormalizePath(uri.AbsolutePath) + uri.Query).ToLowerInvariant();

    private static string NormalizePath(string? path)
    {
        var p = (path ?? string.Empty).Trim().ToLowerInvariant();
        if (p.Length == 0) return "/";
        if (p[0] != '/') p = "/" + p;
        while (p.Length > 1 && p[^1] == '/') p = p[..^1];
        return p;
    }

    private static string PathOnly(string path)
    {
        var at = path.IndexOfAny(['?', '#']);
        return at >= 0 ? path[..at] : path;
    }

    private static string NormalizeTitle(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return string.Empty;
        var chars = value.Trim().ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray();
        return new string(chars);
    }

    private static bool IsArabic(string? text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        var arabicLetters = 0;
        var latinLetters = 0;
        foreach (var ch in text)
        {
            if (ch is >= '؀' and <= 'ۿ') arabicLetters++;
            else if (ch is >= 'A' and <= 'Z' or >= 'a' and <= 'z') latinLetters++;
        }

        return arabicLetters > latinLetters;
    }

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..max];
}
