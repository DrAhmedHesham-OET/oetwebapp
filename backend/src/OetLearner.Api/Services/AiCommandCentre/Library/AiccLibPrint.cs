using System.Globalization;
using System.Text;
using System.Text.Json;
using OetLearner.Api.Domain;
using OetLearner.Api.Services.AiCommandCentre.Writing;

namespace OetLearner.Api.Services.AiCommandCentre.Library;

// The neutral render model. Every export format (PDF, editable document, JSON, Markdown) and the Tutor Book is rendered from the same list of
// blocks, and the canonical text (and its fingerprint) is derived from those blocks only. So "the text in every format equals the approved
// text" (F04) is a comparison of each produced file against one canonical string.

public static class AiccLibBlockKinds
{
    public const string Title = "title";
    public const string Subtitle = "subtitle";
    public const string Heading1 = "h1";
    public const string Heading2 = "h2";
    public const string Paragraph = "p";
    public const string Bullet = "li";
    public const string KeyValue = "kv";
    public const string PageBreak = "pagebreak";
}

/// <summary>One printable block. For a key-value block the first <paramref name="LabelLength"/> characters of the text are the label.</summary>
public sealed record AiccLibBlock(string Kind, string Text, int LabelLength = 0);

public sealed record AiccLibRenderDoc(string Title, string Subject, string Keywords, IReadOnlyList<AiccLibBlock> Blocks);

/// <summary>The bundle facts an export prints and records (never the prompt text).</summary>
public sealed record AiccLibBundleInfo(string Id, string AgentId, int Number, string? Label, string PromptVersion, string? RulebookVersion, string ContentHash);

/// <summary>An approved-or-later version with everything the export needs, loaded and verified once.</summary>
public sealed record AiccLibVersionContext(AiccAsset Asset, AiccAssetVersion Version, AiccLibBundleInfo? Bundle, IReadOnlyList<AiccApproval> Approvals);

public static class AiccLibCanon
{
    /// <summary>The canonical text of a document: the text of every block (whitespace collapsed), one per line. Page breaks carry no text.</summary>
    public static string Text(IReadOnlyList<AiccLibBlock> blocks)
    {
        var sb = new StringBuilder();
        foreach (var block in blocks)
        {
            if (block.Kind == AiccLibBlockKinds.PageBreak) continue;
            if (sb.Length > 0) sb.Append('\n');
            sb.Append(AiccLibText.Collapse(block.Text));
        }

        return sb.ToString();
    }

    public static string Fingerprint(string canonicalText) => AiccHash.Sha256Hex(canonicalText);
}

/// <summary>Finds the answer-key and model-answer parts of an asset's content (properties named answerKey or modelAnswer, at any depth).</summary>
public static class AiccLibAnswers
{
    private static readonly HashSet<string> Names = new(StringComparer.Ordinal) { "answerkey", "modelanswer" };

    public static bool IsAnswerProperty(string name) => Names.Contains(AiccLibText.NormKey(name));

    /// <summary>True when any segment of a content path (for example <c>tasks[2].answerKey.text</c>) is an answer property.</summary>
    public static bool IsAnswerPath(string? path)
    {
        if (string.IsNullOrEmpty(path)) return false;
        foreach (var segment in path.Split(new[] { '.', '[', ']' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (IsAnswerProperty(segment)) return true;
        }

        return false;
    }

    public static IReadOnlyList<AiccLibAnswerSection> Extract(string contentJson)
    {
        var sections = new List<AiccLibAnswerSection>();
        try
        {
            using var doc = JsonDocument.Parse(contentJson);
            Walk(doc.RootElement, "", 0, sections);
        }
        catch (JsonException)
        {
            // Invalid content is refused earlier; nothing to extract.
        }

        return sections;
    }

    private static void Walk(JsonElement element, string path, int depth, List<AiccLibAnswerSection> sections)
    {
        if (depth > 32 || sections.Count >= 500) return;
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                if (AiccAssetText.IsPrivate(property.Name)) continue;
                var childPath = path.Length == 0 ? property.Name : $"{path}.{property.Name}";
                if (IsAnswerProperty(property.Name))
                {
                    sections.Add(new AiccLibAnswerSection(childPath, LinesOf(property.Value)));
                    continue;
                }

                Walk(property.Value, childPath, depth + 1, sections);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            var index = 0;
            foreach (var item in element.EnumerateArray())
            {
                Walk(item, $"{path}[{index}]", depth + 1, sections);
                index++;
            }
        }
    }

    private static IReadOnlyList<string> LinesOf(JsonElement element)
    {
        var lines = new List<string>();
        foreach (var line in AiccAssetText.Flatten(element.GetRawText()))
            lines.Add(line.Key == "$" ? line.Value : $"{line.Key}: {line.Value}");
        return lines;
    }
}

public sealed record AiccLibAnswerSection(string Path, IReadOnlyList<string> Lines);

/// <summary>The fallback print mapper: every non-private value of the content, grouped under its top-level property. Used when no skill-specific
/// <see cref="IAiccPrintMapper"/> handles the asset. Never registered as a mapper itself, so a skill's own mapper always wins.</summary>
public sealed class AiccLibGenericPrintMapper : IAiccPrintMapper
{
    public static readonly AiccLibGenericPrintMapper Instance = new();

    public bool Handles(string skill, string assetType) => true;

    public AiccPrintDocument Map(AiccAsset asset, AiccAssetVersion version)
    {
        var blocks = new List<AiccPrintBlock>();
        string? currentTop = null;
        foreach (var line in AiccAssetText.Flatten(version.ContentJson))
        {
            var path = line.Key;
            if (path == "$")
            {
                blocks.Add(new AiccPrintBlock("paragraph", line.Value, null, path));
                continue;
            }

            var cut = path.IndexOfAny(new[] { '.', '[' });
            var top = cut < 0 ? path : path[..cut];
            var rest = cut < 0 ? "" : path[cut..].TrimStart('.');
            if (!string.Equals(top, currentTop, StringComparison.Ordinal))
            {
                blocks.Add(new AiccPrintBlock("heading", Humanise(top), null, top));
                currentTop = top;
            }

            if (rest.Length == 0) blocks.Add(new AiccPrintBlock("paragraph", line.Value, null, path));
            else blocks.Add(new AiccPrintBlock("keyvalue", rest, [line.Value], path));
        }

        var subtitle = $"{asset.Skill} / {asset.AssetType}";
        var metadata = new Dictionary<string, string>(StringComparer.Ordinal);
        return new AiccPrintDocument(asset.Title, subtitle, blocks, metadata);
    }

    /// <summary>"caseNotes" and "case_notes" both read "Case notes".</summary>
    private static string Humanise(string name)
    {
        var sb = new StringBuilder(name.Length + 4);
        for (var index = 0; index < name.Length; index++)
        {
            var ch = name[index];
            if (ch is '_' or '-')
            {
                sb.Append(' ');
                continue;
            }

            if (index > 0 && char.IsUpper(ch) && char.IsLower(name[index - 1])) sb.Append(' ');
            sb.Append(sb.Length == 0 ? char.ToUpperInvariant(ch) : (index > 0 && char.IsUpper(ch) ? char.ToLowerInvariant(ch) : ch));
        }

        return sb.Length == 0 ? name : sb.ToString();
    }
}

public static class AiccLibPrintBuilder
{
    /// <summary>The skill's own mapper when one is registered for the asset, otherwise the generic mapper.</summary>
    public static AiccPrintDocument Map(IEnumerable<IAiccPrintMapper> mappers, AiccAsset asset, AiccAssetVersion version)
    {
        var mapper = mappers.FirstOrDefault(m => m.Handles(asset.Skill, asset.AssetType)) ?? AiccLibGenericPrintMapper.Instance;
        try
        {
            return WithCaseNoteHeadings(asset, version, mapper.Map(asset, version) ?? AiccLibGenericPrintMapper.Instance.Map(asset, version));
        }
        catch (ApiException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw ApiException.Conflict("aicc_export_mapper_failed",
                $"The print mapper for {asset.Skill} / {asset.AssetType} failed ({ex.GetType().Name}). The content cannot be exported until that is fixed.");
        }
    }

    /// <summary>A Writing case-note section heading ("Past medical history:") is layout, not a patient fact, so every export prints it as a sub-heading,
    /// never as a numbered fact. The Writing mapper prints all notes as one list (block id "case-notes"); this splits that list at its heading lines and
    /// keeps every fact's own line number (model-answer sentences cite them).
    /// shortcut: done here because the Writing mapper belongs to another module; move it into AiccWrPrintMapper when that file is next changed.</summary>
    private static AiccPrintDocument WithCaseNoteHeadings(AiccAsset asset, AiccAssetVersion version, AiccPrintDocument print)
    {
        if (asset.Skill != AiccSkills.Writing || asset.AssetType != AiccWrConstants.AssetType || print.Blocks is null) return print;
        var blocks = print.Blocks.ToList();
        var at = blocks.FindIndex(b => b is { Kind: "list", Id: "case-notes" });
        if (at < 0) return print;
        var notes = AiccWrContentReader.Read(version.ContentJson).Notes;
        if (!notes.Any(n => n.IsHeading)) return print;

        var replaced = new List<AiccPrintBlock>();
        var facts = new List<string>();
        void Flush()
        {
            if (facts.Count == 0) return;
            replaced.Add(new AiccPrintBlock("list", "", facts.ToList(), "case-notes"));
            facts.Clear();
        }

        foreach (var note in notes)
        {
            if (!note.IsHeading)
            {
                facts.Add($"{note.N}. {note.Text}");
                continue;
            }

            Flush();
            if (!string.IsNullOrWhiteSpace(note.Text)) replaced.Add(new AiccPrintBlock("subheading", note.Text.Trim(), null, "case-notes-heading"));
        }

        Flush();
        blocks.RemoveAt(at);
        blocks.InsertRange(at, replaced);
        return print with { Blocks = blocks };
    }

    private sealed record Converted(AiccLibBlock Block, bool IsAnswer);

    /// <summary>True for a section heading that names an answer part: "Model answer", "Answer key" and their plurals.</summary>
    public static bool IsAnswerHeading(string? text)
    {
        var key = AiccLibText.NormKey(text);
        return key is "modelanswer" or "modelanswers" or "answerkey" or "answerkeys";
    }

    /// <summary>The mapper's blocks as render blocks, each flagged when it belongs to an answer part: a block whose content path names an answer
    /// property, or any block under a heading such as "Model answer" (up to the next heading).</summary>
    private static List<Converted> ConvertBlocks(AiccPrintDocument print, string headingKind)
    {
        var result = new List<Converted>();
        if (print.Blocks is null) return result;
        var inAnswerSection = false;
        foreach (var block in print.Blocks)
        {
            if (block is null) continue;
            var text = (block.Text ?? "").Trim();
            var items = new List<string>();
            if (block.Items is not null)
            {
                foreach (var item in block.Items)
                {
                    if (!string.IsNullOrWhiteSpace(item)) items.Add(item.Trim());
                }
            }

            var kind = (block.Kind ?? "").ToLowerInvariant();
            if (kind == "heading") inAnswerSection = IsAnswerHeading(text);
            var isAnswer = inAnswerSection || AiccLibAnswers.IsAnswerPath(block.Id);

            switch (kind)
            {
                case "heading":
                    if (text.Length > 0) result.Add(new Converted(new AiccLibBlock(headingKind, text), isAnswer));
                    break;
                case "subheading":
                    // A heading inside a section (a case-note section title). It does not open or close an answer section.
                    if (text.Length > 0) result.Add(new Converted(new AiccLibBlock(AiccLibBlockKinds.Heading2, text), isAnswer));
                    break;
                case "keyvalue":
                    {
                        if (items.Count > 0)
                        {
                            var joined = string.Join("; ", items);
                            var label = text.Length > 0 ? text + ": " : "";
                            result.Add(new Converted(new AiccLibBlock(AiccLibBlockKinds.KeyValue, label + joined, label.Length), isAnswer));
                        }
                        else if (text.Length > 0)
                        {
                            result.Add(new Converted(new AiccLibBlock(AiccLibBlockKinds.KeyValue, text), isAnswer));
                        }

                        break;
                    }
                default:
                    // paragraph, list and any kind a mapper invents: lead-in text first, then one bullet per item.
                    if (text.Length > 0) result.Add(new Converted(new AiccLibBlock(AiccLibBlockKinds.Paragraph, text), isAnswer));
                    foreach (var item in items) result.Add(new Converted(new AiccLibBlock(AiccLibBlockKinds.Bullet, item), isAnswer));
                    break;
            }
        }

        return result;
    }

    /// <summary>The mapper's blocks as render blocks. <paramref name="headingKind"/> is h1 for a stand-alone export and h2 inside a book. With
    /// <paramref name="excludeAnswerBlocks"/> the answer parts are left out (a Tutor Book prints them in its answer-key section instead).</summary>
    public static List<AiccLibBlock> BodyBlocks(AiccPrintDocument print, bool excludeAnswerBlocks, string headingKind)
        => ConvertBlocks(print, headingKind).Where(c => !excludeAnswerBlocks || !c.IsAnswer).Select(c => c.Block).ToList();

    /// <summary>The printed answer parts of a document (without their section headings), or an empty list when the mapper prints none.</summary>
    public static List<AiccLibBlock> AnswerBlocks(AiccPrintDocument print, string headingKind)
        => ConvertBlocks(print, headingKind).Where(c => c.IsAnswer && c.Block.Kind != headingKind).Select(c => c.Block).ToList();

    private static void Kv(List<AiccLibBlock> blocks, string label, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        blocks.Add(new AiccLibBlock(AiccLibBlockKinds.KeyValue, $"{label}: {value.Trim()}", label.Length + 2));
    }

    /// <summary>The provenance section: stable ids, the content hash, the bundle and rulebook and the human approvals. Printed in every format and part
    /// of the canonical text, so the fidelity check proves the ids and hash survive each format.</summary>
    public static List<AiccLibBlock> Provenance(AiccPrintDocument print, AiccLibVersionContext ctx, string headingKind)
    {
        var asset = ctx.Asset;
        var version = ctx.Version;
        var blocks = new List<AiccLibBlock> { new(headingKind, "Provenance") };
        Kv(blocks, "Asset ID", asset.Id);
        Kv(blocks, "Version ID", version.Id);
        Kv(blocks, "Version number", version.VersionNumber.ToString(CultureInfo.InvariantCulture));
        Kv(blocks, "Skill", asset.Skill);
        Kv(blocks, "Asset type", asset.AssetType);
        Kv(blocks, "Profession", asset.Profession);
        Kv(blocks, "Topic", asset.Topic);
        Kv(blocks, "Difficulty", asset.Difficulty);
        Kv(blocks, "Content hash (SHA-256)", version.ContentHash);
        if (ctx.Bundle is { } bundle)
        {
            Kv(blocks, "Source bundle", $"{bundle.Number.ToString(CultureInfo.InvariantCulture)} ({bundle.Id})");
            Kv(blocks, "Prompt version", bundle.PromptVersion);
        }
        else
        {
            Kv(blocks, "Source bundle", version.SourceBundleId);
        }

        Kv(blocks, "Rulebook version", version.RulebookVersion ?? ctx.Bundle?.RulebookVersion);
        foreach (var approval in ctx.Approvals.Where(p => p.Decision != "rejected").OrderBy(p => p.Ordinal).ThenBy(p => p.CreatedAt))
        {
            Kv(blocks, $"Approval {approval.Ordinal.ToString(CultureInfo.InvariantCulture)}",
                $"{approval.ApproverName} ({approval.Decision}) {AiccHash.Stamp(approval.CreatedAt)}");
        }

        if (print.Metadata is { Count: > 0 })
        {
            foreach (var pair in print.Metadata.OrderBy(entry => entry.Key, StringComparer.Ordinal)) Kv(blocks, pair.Key, pair.Value);
        }

        return blocks;
    }

    /// <summary>The render document of one stand-alone export. Without <paramref name="provenance"/> (a candidate card) the provenance section, with its
    /// content hash, approver names and metadata, is left out and only the version number is printed.</summary>
    public static AiccLibRenderDoc ForVersion(AiccPrintDocument print, AiccLibVersionContext ctx, bool provenance = true)
    {
        var title = string.IsNullOrWhiteSpace(print.Title) ? ctx.Asset.Title : print.Title.Trim();
        var blocks = new List<AiccLibBlock> { new(AiccLibBlockKinds.Title, title) };
        if (!string.IsNullOrWhiteSpace(print.Subtitle)) blocks.Add(new AiccLibBlock(AiccLibBlockKinds.Subtitle, print.Subtitle.Trim()));
        blocks.AddRange(BodyBlocks(print, excludeAnswerBlocks: false, AiccLibBlockKinds.Heading1));
        if (provenance) blocks.AddRange(Provenance(print, ctx, AiccLibBlockKinds.Heading1));
        else blocks.Add(new AiccLibBlock(AiccLibBlockKinds.Paragraph, $"Version {ctx.Version.VersionNumber.ToString(CultureInfo.InvariantCulture)}."));
        var subject = $"{ctx.Asset.Skill} / {ctx.Asset.AssetType} / version {ctx.Version.VersionNumber.ToString(CultureInfo.InvariantCulture)}";
        var keywords = $"asset:{ctx.Asset.Id} version:{ctx.Version.Id}";
        return new AiccLibRenderDoc(title, subject, keywords, blocks);
    }
}
