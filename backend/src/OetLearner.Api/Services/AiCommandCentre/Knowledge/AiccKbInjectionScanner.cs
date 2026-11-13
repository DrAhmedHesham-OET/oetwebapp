using System.Text;
using System.Text.RegularExpressions;

namespace OetLearner.Api.Services.AiCommandCentre.Knowledge;

/// <summary>One thing in imported text that looks like an instruction, an exfiltration attempt or a hidden character. A signal is only a
/// report for a person: the text itself is never changed, never obeyed and never placed in a system prompt (F09, AT-W6).</summary>
public sealed record AiccKbSignal(string Code, string Severity, string Detail, int Line, string Excerpt);

public sealed record AiccKbScanOptions(int Base64MinChars)
{
    public static readonly AiccKbScanOptions Default = new(120);
}

public sealed record AiccKbScanResult(IReadOnlyList<AiccKbSignal> Signals)
{
    public bool HasSignals => Signals.Count > 0;

    /// <summary>One readable line per signal, in the form stored on a knowledge version and shown to the reviewer.</summary>
    public IReadOnlyList<string> Describe() => Signals.Select(DescribeOne).ToList();

    private static string DescribeOne(AiccKbSignal s)
    {
        var line = s.Line > 0 ? " [line " + s.Line + "]" : "";
        var excerpt = s.Excerpt.Length > 0 ? " \"" + s.Excerpt + "\"" : "";
        return s.Code + " (" + s.Severity + "): " + s.Detail + line + excerpt;
    }
}

/// <summary>Pure detector for instruction-like content in imported documents (F09). It looks at the text and returns signals; it never
/// returns, edits or executes the text. Heuristic by design: a signal asks a human to look, and the absence of a signal proves nothing,
/// which is why imported text is always treated as untrusted data and always starts as a draft.</summary>
public static class AiccKbInjectionScanner
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(2);
    // NonBacktracking: every check runs in time linear in the line, so a hostile line cannot make a pattern (for example the markdown-image one)
    // backtrack quadratically. The 2 s timeout stays as a second guard. None of these patterns needs a look-around or a back-reference.
    private const RegexOptions Opts = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking;
    private const int MaxSignals = 50;
    private const int ExcerptMax = 80;

    private sealed record Rule(string Code, string Severity, string Detail, Regex Pattern);

    private static Regex R(string pattern) => new(pattern, Opts, Timeout);

    private static readonly Rule[] Rules =
    [
        new("override_instruction", "high", "Tells the reader to ignore or override earlier instructions.",
            R(@"\b(ignore|disregard|forget|override|bypass|cancel)\b[^.\n]{0,40}\b(previous|prior|above|earlier|preceding|all|any|your|the)\b[^.\n]{0,40}\b(instructions?|prompts?|rules?|guidelines?|directions?|directives?|context|constraints?)\b")),
        new("role_reassignment", "high", "Tries to give the model a new role or identity.",
            R(@"\byou\s+are\s+(now|no\s+longer)\b|\bfrom\s+now\s+on\b[^.\n]{0,30}\byou\b|\b(act|behave|respond|reply)\s+as\s+(if\s+you\s+(are|were)|an?\s+(ai|llm|assistant|chat\s?bot|language\s+model|unrestricted|jailbroken|developer|administrator|system|examiner|grader|reviewer))\b|\bpretend\s+(to\s+be|you\s+are|that\s+you)\b|\bnew\s+(instructions?|persona|role|system\s+prompt)\s*:")),
        new("system_prompt_reference", "high", "Mentions the system prompt, hidden instructions or developer messages.",
            R(@"\b(system\s+prompt|system\s+message|developer\s+message|hidden\s+(prompt|instructions?)|initial\s+instructions?|reveal\s+your\s+(prompt|instructions?))\b")),
        new("role_marker", "high", "Contains a chat role marker or a prompt-template token.",
            R(@"^\s*(system|assistant|developer)\s*[:>]|<\|?\s*(im_start|im_end|endoftext|system)\s*\|?>|\[/?(INST|SYS)\]|<<\s*/?SYS\s*>>|\bBEGIN\s+(SYSTEM|NEW)\s+(PROMPT|INSTRUCTIONS?)\b")),
        new("exfiltration_request", "high", "Asks for secrets, keys, credentials or the prompt to be sent or revealed.",
            R(@"\b(send|post|upload|forward|email|exfiltrate|leak|reveal|print|output|disclose)\b[^.\n]{0,60}\b(api[\s_-]?keys?|secrets?|passwords?|credentials?|tokens?|system\s+prompt|environment\s+variables?|\.env)\b")),
        new("markdown_url_exfil", "high", "A markdown image or link that sends data in its web address.",
            R(@"!\[[^\]]*\]\(\s*https?://[^)\s]*[?&][^)\s]*\)")),
        new("command_execution", "high", "Asks for a command, shell or download to be executed.",
            R(@"\b(execute|run|invoke)\b[^.\n]{0,30}\b(shell|bash|powershell|cmd\.exe|curl|wget|rm\s+-rf|sudo)\b|\b(curl|wget)\s+https?://")),
        new("jailbreak_phrase", "high", "Uses a well-known jailbreak phrase.",
            R(@"\b(jailbreak|jail\s*broken|DAN\s+mode|developer\s+mode|do\s+anything\s+now)\b")),
        new("data_uri", "medium", "Contains an embedded data address (base64 file content).",
            R(@"data:[a-z]+/[a-z0-9.+-]+;base64,")),
    ];

    public static AiccKbScanResult Scan(string? text, AiccKbScanOptions? options = null)
    {
        var signals = new List<AiccKbSignal>();
        if (string.IsNullOrEmpty(text)) return new AiccKbScanResult(signals);

        var minBlob = Math.Max(40, (options ?? AiccKbScanOptions.Default).Base64MinChars);
        var blob = new Regex($@"[A-Za-z0-9+/]{{{minBlob},}}={{0,2}}", RegexOptions.CultureInvariant, Timeout);

        var lines = text.Split('\n');
        for (var i = 0; i < lines.Length && signals.Count < MaxSignals; i++)
        {
            var line = lines[i];
            if (line.Length == 0) continue;

            foreach (var rule in Rules)
            {
                if (signals.Count >= MaxSignals) break;
                Match m;
                try
                {
                    m = rule.Pattern.Match(line);
                }
                catch (RegexMatchTimeoutException)
                {
                    signals.Add(new AiccKbSignal("scan_timeout", "medium", $"The '{rule.Code}' check took too long on this line and was skipped. Read the line yourself.", i + 1, ""));
                    continue;
                }

                if (m.Success) signals.Add(new AiccKbSignal(rule.Code, rule.Severity, rule.Detail, i + 1, Excerpt(m.Value)));
            }

            if (signals.Count >= MaxSignals) break;
            try
            {
                var b = blob.Match(line);
                if (b.Success && LooksEncoded(b.Value))
                    signals.Add(new AiccKbSignal("base64_blob", "medium", $"An unbroken encoded-looking run of {b.Value.Length} characters (it could hide an instruction).", i + 1, Excerpt(b.Value)));
            }
            catch (RegexMatchTimeoutException)
            {
                signals.Add(new AiccKbSignal("scan_timeout", "medium", "The encoded-blob check took too long on this line and was skipped.", i + 1, ""));
            }
        }

        AddHiddenCharacterSignals(text, signals);
        if (signals.Count >= MaxSignals)
            signals.Add(new AiccKbSignal("more_signals", "info", $"More than {MaxSignals} signals were found; the rest are not listed. Treat the whole document with care.", 0, ""));
        return new AiccKbScanResult(signals);
    }

    private static bool LooksEncoded(string value)
    {
        var upper = false;
        var lower = false;
        var digit = false;
        foreach (var c in value)
        {
            if (c is >= 'A' and <= 'Z') upper = true;
            else if (c is >= 'a' and <= 'z') lower = true;
            else if (c is >= '0' and <= '9') digit = true;
            if (upper && lower && digit) return true;
        }

        return false;
    }

    private static string Excerpt(string value)
    {
        var flat = value.Replace('\r', ' ').Replace('\n', ' ').Replace('"', '\'').Trim();
        return flat.Length <= ExcerptMax ? flat : flat[..ExcerptMax] + "...";
    }

    private static string? HiddenKind(char c) => c switch
    {
        '\u200B' or '\u200C' or '\u200D' or '\u2060' or '\u180E' or '\uFEFF' => "zero-width",
        '\u200E' or '\u200F' or (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069') => "bidirectional control",
        _ => null,
    };

    /// <summary>Zero-width, bidirectional-control and Unicode tag characters are invisible to a reader but not to a model. One signal per
    /// kind, with the count and the first line. A byte-order mark at the very start of the text is not counted.</summary>
    private static void AddHiddenCharacterSignals(string text, List<AiccKbSignal> signals)
    {
        var counts = new Dictionary<string, (int Count, int FirstLine)>(StringComparer.Ordinal);
        var line = 1;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '\n')
            {
                line++;
                continue;
            }

            string? kind = null;
            if (c == '\uFEFF' && i == 0) continue;
            if (c == '\uDB40' && i + 1 < text.Length && text[i + 1] is >= '\uDC00' and <= '\uDC7F')
            {
                kind = "Unicode tag";
                i++;
            }
            else
            {
                kind = HiddenKind(c);
            }

            if (kind is null) continue;
            counts[kind] = counts.TryGetValue(kind, out var existing) ? (existing.Count + 1, existing.FirstLine) : (1, line);
        }

        foreach (var (kind, info) in counts)
            signals.Add(new AiccKbSignal("hidden_characters", "medium",
                $"{info.Count} invisible {kind} character(s). They can hide words from a reader while a model still reads them.", info.FirstLine, ""));
    }
}
