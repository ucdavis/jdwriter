using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Server.Core.Ai;
using Server.Core.Data;
using Server.Core.Domain;
using Server.Core.Intake;
using Server.Core.Titles;

namespace Server.Core.Ingest;

/// <summary>
/// Job descriptions from units outside the college, added to the corpus from ordinary documents.
///
/// Those JDs cannot be exported from HRTMS in its labelled format; they arrive as Word (or PDF, or
/// text) copies out of JDX, stating their UC job TITLE but not their code. So, per document:
///
/// 1. The title it states is resolved to a job code through the title reference, exactly as the
///    standards bootstrap resolves a standard's title. A title that does not resolve, or resolves
///    to more than one class, is reported and the document is not filed — evidence filed under the
///    wrong class would quietly skew that class's envelope, so this never guesses. It runs before
///    any model call, so an unusable file costs nothing.
/// 2. A superseded code is remapped to its successor, as every other path that files a JD does,
///    and the result must be on UC Davis payroll: a matrix-only class is one nobody could use.
/// 3. The model distils the document into the corpus shape (functions, % time, duties,
///    qualifications) — the same distillation Classify uses, and the same record shape.
/// 4. The JD is filed with <see cref="CorpusOrigin.Imported"/>, so it can always be told apart from
///    an HRTMS export, and the original is kept as bytes in the database only.
///
/// Filed JDs count at the class's next rebuild, where the admin queue lists them.
/// </summary>
/// <summary>One document's result in a re-read: why it was discarded, or where it moved.</summary>
public sealed class ReparsedDocument
{
    public string FileName { get; set; } = "";
    public string Reason { get; set; } = "";
}

public sealed class ReparseSummary
{
    /// <summary>Re-read from their layout into verbatim records.</summary>
    public int Reparsed { get; set; }

    /// <summary>Incomplete — no responsibilities — and removed from the corpus.</summary>
    public List<ReparsedDocument> Discarded { get; set; } = [];

    /// <summary>Refused earlier as incomplete under a stricter rule, and filed now.</summary>
    public List<ReparsedDocument> Restored { get; set; } = [];

    /// <summary>Filed under a different class than before: the code the document states.</summary>
    public List<ReparsedDocument> Refiled { get; set; } = [];

    /// <summary>Layouts the parser doesn't recognize, left as they were.</summary>
    public int Unrecognized { get; set; }
}

public sealed partial class CorpusDocuments
{
    /// <summary>How far into a document its title is looked for: it is stated at the top.</summary>
    private const int TitleSearchLines = 40;

    /// <summary>A title cell is short. Longer lines are prose, never a title.</summary>
    private const int MaxTitleLength = 80;

    /// <summary>"Job Title:", "UC Job Title", "Payroll Title -" — a label naming the classification title.</summary>
    [GeneratedRegex(@"^\s*(?<label>[A-Za-z][A-Za-z /]{0,40}?title)\s*[:\-–—]?\s*(?<value>.*)$", RegexOptions.IgnoreCase)]
    private static partial Regex TitleLabel();

    private readonly AppDbContext _db;
    private readonly ITitleCodeService _titleCodes;
    private readonly IDescriptionClassifier _classifier;
    private readonly IStructuredLlm _llm;

    public CorpusDocuments(
        AppDbContext db, ITitleCodeService titleCodes, IDescriptionClassifier classifier, IStructuredLlm llm)
    {
        _db = db;
        _titleCodes = titleCodes;
        _classifier = classifier;
        _llm = llm;
    }

    /// <summary>
    /// Read, resolve, distil and file one document. Never throws for a bad document: every outcome,
    /// including a failure and its reason, comes back to the admin.
    /// </summary>
    public async Task<UploadOutcome> ImportAsync(
        string name, byte[] bytes, string mime, int? userId, CancellationToken ct = default)
    {
        var outcome = new UploadOutcome { FileName = name };

        DocKind kind;
        try
        {
            kind = TextExtractor.KindFor(name, mime);
        }
        catch (ExtractionException ex)
        {
            // A legacy .doc gets the extractor's own advice (save as .docx); anything else is simply
            // not a document this panel reads.
            return Failed(outcome, ex.Message.StartsWith("Unsupported file type", StringComparison.Ordinal)
                ? "Only Word (.docx), PDF and text files can be added here."
                : WithoutPasteHint(ex.Message));
        }

        if (kind == DocKind.Html)
        {
            // The extractor passes HTML through untouched, for the HRTMS parser. A Word-saved web
            // page is mostly markup, so it is turned away with the fix rather than read badly.
            return Failed(outcome,
                "HTML isn't read here. Open it in Word and save it as a Word Document (.docx).");
        }

        Extraction extraction;
        try
        {
            extraction = TextExtractor.Extract(bytes, name, mime);
        }
        catch (ExtractionException ex)
        {
            return Failed(outcome, WithoutPasteHint(ex.Message));
        }

        // Identity is the WORDS, not the file: Word rewrites a .docx on every save, so the same JD
        // saved twice has different bytes, and can differ in spacing, but has the same words.
        var words = Whitespace().Replace(extraction.Text, " ").Trim();
        var sha = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(words)));
        if (await _db.CorpusUploads.AnyAsync(u => u.Sha256 == sha, ct))
        {
            outcome.Result = "duplicate";
            return outcome;
        }

        // Personal details go before anything reads it: the layout parser, the AI and the kept
        // original. Identity (above) is the words as uploaded, so the same file is still a duplicate.
        var text = PersonalInfo.Remove(extraction.Text).Text;
        if (kind == DocKind.Docx)
        {
            try
            {
                bytes = WordPersonalInfo.Remove(bytes).Bytes;
            }
            catch (ExtractionException ex)
            {
                return Failed(outcome, ex.Message);
            }
        }

        var index = await _titleCodes.GetAsync(ct);

        // A recognized layout — an HRTMS export saved as Word — is parsed straight from the
        // document, wording and all, into the same record an in-unit export makes. No model.
        if (kind == DocKind.Docx && WordJobDescriptions.TryParse(bytes, name) is { } parsed)
        {
            return await FileParsedAsync(outcome, parsed, name, bytes, sha, index, userId, ct);
        }

        var stated = StatedTitle(text, index);
        if (stated.Code is null)
        {
            return Failed(outcome, stated.Problem!);
        }

        // Filed only under a class UC Davis can use. A title can resolve to a matrix-only code — one
        // UC defines but UC Davis doesn't have on payroll — and a JD filed there would build a class
        // nobody could write against. Checked before the model call, on the code the JD would be
        // FILED under (after remapping).
        var code = index.ResolveCode(stated.Code.Code);
        var filedUnder = index.FindByCode(code);
        if (filedUnder is null || !filedUnder.IsInUse)
        {
            return Failed(outcome, $"Its title matches {stated.Code.Title} ({code}), which isn't on UC Davis payroll, so it can't be used here.");
        }

        if (!_llm.HasApiKey)
        {
            return Failed(outcome, "No AI provider is configured, so the document can't be read into the corpus.");
        }

        DistilledJd distilled;
        try
        {
            distilled = await _classifier.DistillAsync(text, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Failed(outcome, "The AI couldn't read this document. Try it again; if it fails twice, check the file opens in Word.");
        }

        if (distilled.Functions.Count == 0)
        {
            return Failed(outcome, "No responsibilities were found in it — is it a complete job description?");
        }

        var record = ClassifySubmissions.ToJobDescription(distilled);
        record.UcJobCode = code;
        record.UcJobTitle = filedUnder.Title;
        record.OriginalUcJobCode = string.Equals(stated.Code.Code, code, StringComparison.Ordinal) ? null : stated.Code.Code;
        record.Origin = CorpusOrigin.Imported;

        var now = DateTimeOffset.UtcNow;
        record.AddedAt = now;
        var original = new CorpusUpload
        {
            FileName = name,
            Sha256 = sha,
            Content = bytes,
            SizeBytes = bytes.Length,
            Source = CorpusUploadSource.Document,
            Status = CorpusUploadStatus.Filed,
            UcJobCode = record.UcJobCode,
            UcJobTitle = record.UcJobTitle,
            OriginalUcJobCode = record.OriginalUcJobCode,
            UploadedByUserId = userId,
            UploadedAt = now,
        };

        _db.CorpusUploads.Add(original);
        await _db.SaveChangesAsync(ct); // assigns the original's id, which names the corpus record

        record.SourceFile = CorpusNames.Imported(sha);
        _db.JobDescriptions.Add(record);
        await _db.SaveChangesAsync(ct);

        outcome.Result = "added";
        outcome.UcJobCode = record.UcJobCode;
        outcome.Title = record.UcJobTitle;
        outcome.ReadBy = "ai";
        return outcome;
    }

    /// <summary>
    /// File a JD parsed from its Word layout, as an in-unit export is filed: under the job code it
    /// states (an export is authoritative about its own class), remapped if superseded. A code the
    /// title reference lacks or has off payroll is vouched for by the export first
    /// (<see cref="VouchForCodeAsync"/>). A newer export of the same position replaces the earlier
    /// import of it.
    /// </summary>
    private async Task<UploadOutcome> FileParsedAsync(
        UploadOutcome outcome, HrtmsRecord parsed, string name, byte[] bytes, string sha,
        TitleCodeIndex index, int? userId, CancellationToken ct)
    {
        outcome.ReadBy = "parsed";
        if (WordJobDescriptions.Incomplete(parsed) is null)
        {
            (index, outcome.Note) = await VouchForCodeAsync(parsed, index, userId, ct);
        }

        var (record, problem) = Entity(parsed, index);
        if (record is null)
        {
            return Failed(outcome, problem!);
        }

        var now = DateTimeOffset.UtcNow;
        var original = new CorpusUpload
        {
            FileName = name,
            Sha256 = sha,
            Content = bytes,
            SizeBytes = bytes.Length,
            Source = CorpusUploadSource.Document,
            Status = CorpusUploadStatus.Filed,
            UcJobCode = record.UcJobCode,
            UcJobTitle = record.UcJobTitle,
            OriginalUcJobCode = record.OriginalUcJobCode,
            UploadedByUserId = userId,
            UploadedAt = now,
        };
        _db.CorpusUploads.Add(original);
        await _db.SaveChangesAsync(ct); // assigns the original's id, which names the corpus record

        await ReplaceSamePositionAsync(record, ct);
        record.SourceFile = CorpusNames.Imported(sha);
        record.AddedAt = now;
        _db.JobDescriptions.Add(record);
        await _db.SaveChangesAsync(ct);

        outcome.Result = "added";
        outcome.UcJobCode = record.UcJobCode;
        outcome.Title = record.UcJobTitle;
        return outcome;
    }

    private const string IncompletePrefix = "Incomplete, so not added:";

    /// <summary>A parsed JD as a corpus record, or why it can't be one.</summary>
    private static (JobDescription? Record, string? Problem) Entity(HrtmsRecord parsed, TitleCodeIndex index)
    {
        if (WordJobDescriptions.Incomplete(parsed) is { } incomplete)
        {
            return (null, $"{IncompletePrefix} {incomplete}");
        }

        if (index.FindByCode(parsed.UcJobCode) is null)
        {
            return (null, $"Its job code {parsed.UcJobCode} isn't in the title reference.");
        }

        var code = index.ResolveCode(parsed.UcJobCode);
        var filed = index.FindByCode(code);
        if (filed is null || !filed.IsInUse)
        {
            return (null, filed?.ActiveOverride == false
                ? $"Its job code {code} is marked not active at UC Davis. Mark it active under Back end → Codes, then add this JD again."
                : $"Its job code {code} isn't on UC Davis payroll, so it can't be used here.");
        }

        var record = parsed.ToEntity(code);
        record.Origin = CorpusOrigin.Imported;
        return (record, null);
    }

    /// <summary>
    /// A JD export is UC Davis's own record of a position, so the job code it states is in use here
    /// even when the title reference — older than the export — doesn't list it, or lists it off
    /// payroll. Codes are issued faster than the reference is refreshed (006430–006463 postdate both
    /// it and the July 2025 Career Tracks listing), and refusing such a JD left its class unbuildable.
    ///
    /// A code the reference lacks is added from the export's own title and grade, as
    /// <see cref="TitleCode.ExportSource"/>; a later Career Tracks listing fills in its family. A
    /// code it lists off payroll is marked active, as an admin would on the Codes page. An admin's
    /// explicit "not active" is not overruled. Returns the index as it now stands, and a note for the
    /// admin naming what changed, including any supersession the new code began.
    /// </summary>
    private async Task<(TitleCodeIndex Index, string? Note)> VouchForCodeAsync(
        HrtmsRecord parsed, TitleCodeIndex index, int? userId, CancellationToken ct)
    {
        var code = TitleCodeIndex.Pad(parsed.UcJobCode);
        var stated = index.FindByCode(code);
        if (code == "000000" || (stated != null && stated.IsInUse))
        {
            return (index, null);
        }

        string note;
        if (stated is null)
        {
            var title = parsed.UcJobTitle.Trim();
            if (title.Length == 0)
            {
                // Without its title there is nothing to list the code under.
                return (index, null);
            }

            _db.TitleCodes.Add(new TitleCode
            {
                Code = code,
                Title = title,
                TitleKey = TitleNormalizer.TitleKey(title),
                TitleCodeKey = TitleNormalizer.TitleCodeKey(title),
                Grade = parsed.SalaryGrade.Trim(),
                Source = TitleCode.ExportSource,
            });
            note = $"{title} ({code}) was new to the job codes, so it was added from this JD.";
        }
        else
        {
            var existing = (await _db.CodeActiveOverrides.ToListAsync(ct))
                .Where(o => TitleCodeIndex.Pad(o.UcJobCode) == code)
                .ToList();
            if (existing.Any(o => !o.IsActive))
            {
                return (index, null);
            }

            _db.CodeActiveOverrides.RemoveRange(existing);
            _db.CodeActiveOverrides.Add(new CodeActiveOverride
            {
                UcJobCode = stated.Code,
                IsActive = true,
                DecidedByUserId = userId,
                DecidedAt = DateTimeOffset.UtcNow,
            });
            note = $"{stated.Title} ({code}) wasn't listed as active at UC Davis, so this JD marked it active.";
        }

        await _db.SaveChangesAsync(ct);
        _titleCodes.Invalidate();
        var after = await _titleCodes.GetAsync(ct);

        var was = index.AllSupersessions().Select(s => (s.FromCode, s.ToCode)).ToHashSet();
        foreach (var s in after.AllSupersessions().Where(s => !was.Contains((s.FromCode, s.ToCode))))
        {
            note += $" {s.FromTitle} ({s.FromCode}) is now superseded by {s.ToTitle} ({s.ToCode}).";
        }

        return (after, note);
    }

    /// <summary>A newer export of a position replaces the earlier import of it, as in-unit re-exports do.</summary>
    private async Task ReplaceSamePositionAsync(JobDescription record, CancellationToken ct)
    {
        if (!string.IsNullOrEmpty(record.UcPathPositionNumber))
        {
            _db.JobDescriptions.RemoveRange(await _db.JobDescriptions
                .Where(j => j.Origin == CorpusOrigin.Imported
                            && j.UcJobCode == record.UcJobCode
                            && j.UcPathPositionNumber == record.UcPathPositionNumber)
                .ToListAsync(ct));
        }
    }

    /// <summary>
    /// Re-read every imported Word document from its stored original with the layout parser, so JDs
    /// imported before it existed — condensed by a model — become the same verbatim records an
    /// in-unit export makes. An incomplete one is discarded; an unrecognized layout is left as it was.
    /// A document once refused as incomplete is read again too: the rule was stricter once (it wanted
    /// duties under every responsibility, which older JDs don't list), and one that passes now is
    /// filed. Re-read JDs count at their class's next rebuild.
    /// </summary>
    public async Task<ReparseSummary> ReparseAsync(CancellationToken ct = default)
    {
        var index = await _titleCodes.GetAsync(ct);
        var uploads = await _db.CorpusUploads
            .Where(u => u.Source == CorpusUploadSource.Document
                        && (u.Status == CorpusUploadStatus.Filed
                            || (u.Status == CorpusUploadStatus.Failed && u.Error != null && u.Error.StartsWith(IncompletePrefix))))
            .OrderBy(u => u.Id)
            .ToListAsync(ct);

        var summary = new ReparseSummary();
        var now = DateTimeOffset.UtcNow;
        foreach (var upload in uploads)
        {
            var sourceFile = CorpusNames.Imported(upload.Sha256);
            var parsed = upload.FileName.EndsWith(".docx", StringComparison.OrdinalIgnoreCase)
                ? WordJobDescriptions.TryParse(upload.Content, upload.FileName)
                : null;
            if (parsed is null)
            {
                summary.Unrecognized++;
                continue;
            }

            var existing = await _db.JobDescriptions.Where(j => j.SourceFile == sourceFile).ToListAsync(ct);
            _db.JobDescriptions.RemoveRange(existing);

            var (record, problem) = Entity(parsed, index);
            var wasRefused = upload.Status == CorpusUploadStatus.Failed;
            if (record is null)
            {
                if (wasRefused)
                {
                    // Still refused: it stays as it was, with the reason as it reads now.
                    upload.Error = problem;
                    await _db.SaveChangesAsync(ct);
                    continue;
                }

                upload.Status = CorpusUploadStatus.Failed;
                upload.Error = problem;
                summary.Discarded.Add(new ReparsedDocument { FileName = upload.FileName, Reason = problem! });
                await _db.SaveChangesAsync(ct);
                continue;
            }

            if (existing.Count > 0 && existing[0].UcJobCode != record.UcJobCode)
            {
                summary.Refiled.Add(new ReparsedDocument
                {
                    FileName = upload.FileName,
                    Reason = $"{existing[0].UcJobCode} → {record.UcJobCode} (the code it states)",
                });
            }

            await ReplaceSamePositionAsync(record, ct);
            record.SourceFile = sourceFile;
            record.AddedAt = now;
            _db.JobDescriptions.Add(record);
            upload.UcJobCode = record.UcJobCode;
            upload.UcJobTitle = record.UcJobTitle;
            upload.OriginalUcJobCode = record.OriginalUcJobCode;
            if (wasRefused)
            {
                // Refused before JD names became stable, a class built from it still lists it by its
                // old row-id name: the rename that migration made for every JD on file, made now.
                var oldName = $"import/document-{upload.Id}";
                foreach (var f in await _db.ProfileSourceFiles.Where(f => f.SourceFile == oldName).ToListAsync(ct))
                {
                    f.SourceFile = sourceFile;
                }

                foreach (var c in await _db.JdCoverages.Where(c => c.SourceFile == oldName).ToListAsync(ct))
                {
                    c.SourceFile = sourceFile;
                }

                upload.Status = CorpusUploadStatus.Filed;
                upload.Error = null;
                summary.Restored.Add(new ReparsedDocument { FileName = upload.FileName, Reason = $"filed under {record.UcJobCode}" });
            }
            else
            {
                summary.Reparsed++;
            }
            await _db.SaveChangesAsync(ct);
        }

        return summary;
    }

    /// <summary>
    /// The UC job title a document states, resolved to its reference row.
    ///
    /// A LABELLED title ("Job Title: Financial Analyst 3", or the label alone with the title on the
    /// next line, as a Word table cell extracts) is trusted first. Only when there is none is a bare
    /// line near the top accepted — a heading that is itself a title. Working titles are skipped:
    /// they are the unit's name for the job, not its classification.
    ///
    /// Two different classes found at the same level is ambiguous, and returns no code: the admin is
    /// told which titles were seen, rather than the document being filed under either.
    /// </summary>
    public static (TitleCode? Code, string? Problem) StatedTitle(string text, TitleCodeIndex index)
    {
        var lines = text.Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.Length > 0)
            .Take(TitleSearchLines)
            .ToList();

        var labelled = new List<string>();
        var bare = new List<string>();
        for (var i = 0; i < lines.Count; i++)
        {
            foreach (var cell in lines[i].Split('\t', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                var m = TitleLabel().Match(cell);
                if (m.Success)
                {
                    if (m.Groups["label"].Value.Contains("working", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var value = m.Groups["value"].Value.Trim();
                    if (value.Length == 0 && i + 1 < lines.Count)
                    {
                        value = lines[i + 1];
                    }

                    labelled.Add(value);
                }
                else
                {
                    bare.Add(cell);
                }
            }
        }

        foreach (var candidates in new[] { labelled, bare })
        {
            var found = candidates
                .Where(c => c.Length > 0 && c.Length <= MaxTitleLength)
                .Select(c => (Text: c, Code: index.FindTitleCode(c)))
                .Where(x => x.Code is not null)
                .ToList();
            var codes = found.Select(x => x.Code!).DistinctBy(c => c.Code).ToList();
            if (codes.Count == 1)
            {
                return (codes[0], null);
            }

            if (codes.Count > 1)
            {
                return (null, $"It names more than one UC job title ({string.Join(", ", found.Select(x => x.Text).Distinct())}), so it isn't clear which class it belongs to.");
            }
        }

        var shown = labelled.FirstOrDefault(l => l.Length > 0);
        return (null, shown is not null
            ? $"Its title “{shown}” doesn't match a UC job title, or matches more than one."
            : "No UC job title was found at the top of the document. Put the title first, as “Job Title: …”.");
    }

    /// <summary>
    /// The extractor's messages are written for Classify, which has a text box to paste into; this
    /// panel has none, so that suggestion is dropped.
    /// </summary>
    private static string WithoutPasteHint(string message) =>
        PasteHint().Replace(message, ".");

    [GeneratedRegex(@"(,| —) (or paste|try pasting) the text below\.$")]
    private static partial Regex PasteHint();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    private static UploadOutcome Failed(UploadOutcome outcome, string error)
    {
        outcome.Result = "failed";
        outcome.Error = error;
        return outcome;
    }
}
