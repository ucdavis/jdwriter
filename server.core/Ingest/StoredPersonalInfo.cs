using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Server.Core.Data;
using Server.Core.Domain;

namespace Server.Core.Ingest;

/// <summary>
/// Personal details are never stored in a job description or anything built from one (decided
/// 2026-11-30): not in a Classify submission, an HRTMS export, an imported document or a class
/// built from them. <see cref="AppDbContext"/> cleans every save through <see cref="CleanPending"/>,
/// so no path that files a JD (the CLI load, an admin upload, Classify, a document import, a
/// package import, a class rebuild) can store what <see cref="PersonalInfo"/> finds.
///
/// What is cleaned:
///   - corpus records: working title, summary, function names, duties and qualifications;
///   - every text line built from them: class profiles, consolidated functions and qualifications,
///     dropped items and envelopes, department templates included;
///   - the originals kept as bytes (<see cref="CorpusUpload.Content"/>).
///
/// What is not: JDs being written in the app (an author's own words, which they see and edit),
/// and the official standards.
///
/// Data stored before this rule is cleaned by an admin from Back end → Settings, previewed first
/// (<see cref="PlanAsync"/>), never at startup: it edits kept originals in place, which can't be
/// undone, so it runs only when asked, after the admin has seen what changes.
/// </summary>
public static class StoredPersonalInfo
{
    /// <summary>Clean everything about to be saved. Called by <see cref="AppDbContext"/> on every save.</summary>
    public static void CleanPending(ChangeTracker tracker)
    {
        foreach (var entry in tracker.Entries().ToList())
        {
            if (entry.State != EntityState.Added && entry.State != EntityState.Modified)
            {
                continue;
            }

            var upload = entry.Entity as CorpusUpload;
            if (upload == null)
            {
                Clean(entry.Entity);
            }
            else if (entry.State == EntityState.Added || entry.Property(nameof(CorpusUpload.Content)).IsModified)
            {
                // Fails closed: an original that can't be read to be checked is not kept. A failed
                // upload keeps its record and reason without its bytes (nothing reads them again); any
                // other has already been read on its way in, so it is a crafted or damaged file.
                var cleaned = CleanOriginal(upload.FileName, upload.Source, upload.Content);
                if (cleaned == null)
                {
                    if (upload.Status != CorpusUploadStatus.Failed)
                    {
                        throw new InvalidOperationException(
                            "A kept original couldn't be checked for personal details, so it was not saved.");
                    }

                    upload.Content = [];
                    upload.SizeBytes = 0;
                }
                else if (!ReferenceEquals(cleaned.Bytes, upload.Content))
                {
                    upload.Content = cleaned.Bytes;
                    upload.SizeBytes = cleaned.Bytes.Length;
                }
            }
        }
    }

    /// <summary>Clean one record's text in place. Returns how many details were removed.</summary>
    public static int Clean(object entity)
    {
        var removed = 0;
        string Strip(string text)
        {
            var r = PersonalInfo.Remove(text);
            removed += r.Removed;
            return r.Text;
        }

        var jd = entity as JobDescription;
        var responsibility = entity as JdResponsibility;
        var item = entity as ITextItem;
        var template = entity as DepartmentTemplate;
        if (template != null)
        {
            template.Department = Strip(template.Department);
            if (template.EnvelopeJson.Length > 0)
            {
                var cleaned = JsonPersonalInfo.Remove(template.EnvelopeJson);
                template.EnvelopeJson = cleaned.Json;
                removed += cleaned.Removed;
            }
        }
        else if (jd != null)
        {
            jd.WorkingTitle = Strip(jd.WorkingTitle);
            jd.JobSummary = Strip(jd.JobSummary);
        }
        else if (responsibility != null)
        {
            responsibility.FunctionName = Strip(responsibility.FunctionName);
        }
        else if (item != null && BuiltFromJobDescriptions(item))
        {
            item.Text = Strip(item.Text);
        }

        return removed;
    }

    /// <summary>An author's JD in progress and the official standards are not JD evidence.</summary>
    private static bool BuiltFromJobDescriptions(ITextItem item) =>
        item is not AuthoredJdDuty && item is not AuthoredJdListItem && item is not JobStandardItem;

    /// <summary>
    /// An original as it may be kept: a Word document cleaned in place; a PDF replaced by the text
    /// read from it, cleaned (a PDF can't be edited, and names its author in its metadata); an
    /// HTML export or text cleaned as text. The same array comes back when nothing changed, and
    /// null when it can't be read to be checked (a save then refuses it; the admin plan skips it).
    /// </summary>
    public static CleanedOriginal? CleanOriginal(string fileName, CorpusUploadSource source, byte[] content)
    {
        if (content.Length == 0)
        {
            return new CleanedOriginal(content, OriginalKind.Text, 0);
        }

        if (source == CorpusUploadSource.Document && fileName.EndsWith(".docx", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var (bytes, removed) = WordPersonalInfo.Remove(content);
                return new CleanedOriginal(bytes, OriginalKind.Word, removed);
            }
            catch (ExtractionException)
            {
                return null;
            }
        }

        if (IsPdf(content))
        {
            try
            {
                var text = PersonalInfo.Remove(TextExtractor.Extract(content, fileName, "application/pdf").Text);
                return new CleanedOriginal(Encoding.UTF8.GetBytes(text.Text), OriginalKind.Pdf, text.Removed);
            }
            catch (ExtractionException)
            {
                return null;
            }
        }

        string decoded;
        using (var reader = new StreamReader(new MemoryStream(content), Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
        {
            decoded = reader.ReadToEnd();
        }

        var cleaned = PersonalInfo.Remove(decoded);
        var kept = cleaned.Removed == 0 ? content : Encoding.UTF8.GetBytes(cleaned.Text);
        return new CleanedOriginal(kept, OriginalKind.Text, cleaned.Removed);
    }

    private static bool IsPdf(byte[] content) =>
        content.Length >= 5 && content[0] == '%' && content[1] == 'P' && content[2] == 'D' && content[3] == 'F' && content[4] == '-';

    /// <summary>
    /// What cleaning data stored before this rule would change, and with <paramref name="apply"/>,
    /// the change itself. An admin action, never a startup step: it is previewed first, and only
    /// changes anything when asked. One original that can't be read is skipped and named, never
    /// allowed to stop the rest. Running it again changes nothing. Nothing removed is logged.
    /// </summary>
    public static async Task<PersonalInfoPlan> PlanAsync(AppDbContext db, bool apply, CancellationToken ct = default)
    {
        var plan = new PersonalInfoPlan { Applied = apply };

        // One original at a time: together they are the largest thing in the database.
        var ids = await db.CorpusUploads.Select(u => u.Id).OrderBy(id => id).ToListAsync(ct);
        foreach (var id in ids)
        {
            var upload = await db.CorpusUploads.SingleAsync(u => u.Id == id, ct);
            CleanedOriginal? cleaned;
            try
            {
                cleaned = CleanOriginal(upload.FileName, upload.Source, upload.Content);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                cleaned = null;
            }

            if (cleaned == null)
            {
                plan.Skipped.Add(upload.FileName);
            }
            else if (!ReferenceEquals(cleaned.Bytes, upload.Content))
            {
                plan.Count(cleaned);
                if (apply)
                {
                    upload.Content = cleaned.Bytes;
                    upload.SizeBytes = cleaned.Bytes.Length;
                    await db.SaveChangesAsync(ct);
                }
            }

            db.ChangeTracker.Clear();
        }

        await TextAsync(db.JobDescriptions, "Corpus JD — title or summary");
        await TextAsync(db.JdResponsibilities, "Corpus JD — function");
        await TextAsync(db.JdDuties, "Corpus JD — duty");
        await TextAsync(db.JdQualificationItems, "Corpus JD — qualification");
        await TextAsync(db.ProfileFunctionSampleDuties, "Class — sample duty");
        await TextAsync(db.ProfileQualItems, "Class — qualification");
        await TextAsync(db.ProfileDroppedItems, "Class — dropped item");
        await TextAsync(db.ConsolidatedFunctionMembers, "Class — consolidated function");
        await TextAsync(db.ConsolidatedFunctionSampleDuties, "Class — consolidated duty");
        await TextAsync(db.ConsolidatedQualMembers, "Class — consolidated qualification");
        await TextAsync(db.EnvelopeDuties, "Envelope — duty");
        await TextAsync(db.EnvelopeListItems, "Envelope — list item");
        return plan;

        async Task TextAsync<T>(DbSet<T> set, string where) where T : class
        {
            foreach (var row in await set.ToListAsync(ct))
            {
                // Cleaned in memory either way; only an apply saves it.
                if (Clean(row) > 0)
                {
                    plan.AddLine(where, TextOf(row));
                }
            }

            if (apply)
            {
                await db.SaveChangesAsync(ct);
            }

            db.ChangeTracker.Clear();
        }
    }

    private static string TextOf(object row)
    {
        var jd = row as JobDescription;
        var responsibility = row as JdResponsibility;
        var item = row as ITextItem;
        if (jd != null)
        {
            return jd.WorkingTitle + " — " + jd.JobSummary;
        }

        if (responsibility != null)
        {
            return responsibility.FunctionName;
        }

        return item?.Text ?? "";
    }
}

public enum OriginalKind
{
    Word,
    Pdf,
    Text,
}

/// <summary>An original as it may be kept, and how many details were removed from its text.</summary>
public sealed record CleanedOriginal(byte[] Bytes, OriginalKind Kind, int Removed);

/// <summary>
/// What the cleanup of stored data changes (a preview) or changed. Lines are shown already cleaned,
/// so the preview itself carries nothing personal.
/// </summary>
public sealed class PersonalInfoPlan
{
    /// <summary>How many changed lines are listed; the rest are counted.</summary>
    public const int ShownLines = 200;

    public bool Applied { get; set; }

    /// <summary>Word originals with personal details in their text.</summary>
    public int WordFiles { get; set; }

    /// <summary>Word originals whose only change is the names Word records of its authors.</summary>
    public int WordAuthorsOnly { get; set; }

    /// <summary>PDF originals, kept as their cleaned text.</summary>
    public int PdfFiles { get; set; }

    /// <summary>HRTMS exports and Classify text with personal details.</summary>
    public int TextFiles { get; set; }

    /// <summary>Stored lines of JD text that change.</summary>
    public int TextLines { get; set; }

    public List<PersonalInfoLine> Lines { get; set; } = [];

    /// <summary>Originals that couldn't be read to be checked, left as they are.</summary>
    public List<string> Skipped { get; set; } = [];

    internal void Count(CleanedOriginal cleaned)
    {
        if (cleaned.Kind == OriginalKind.Pdf)
        {
            PdfFiles++;
        }
        else if (cleaned.Kind == OriginalKind.Word && cleaned.Removed == 0)
        {
            WordAuthorsOnly++;
        }
        else if (cleaned.Kind == OriginalKind.Word)
        {
            WordFiles++;
        }
        else
        {
            TextFiles++;
        }
    }

    internal void AddLine(string where, string cleanedText)
    {
        TextLines++;
        if (Lines.Count < ShownLines)
        {
            Lines.Add(new PersonalInfoLine { Where = where, Text = Excerpt(cleanedText) });
        }
    }

    /// <summary>The cleaned text around its first removal.</summary>
    private static string Excerpt(string text)
    {
        const int around = 80;
        var at = text.IndexOf(PersonalInfo.Marker, StringComparison.Ordinal);
        var start = Math.Max(0, at - around);
        var end = Math.Min(text.Length, at + PersonalInfo.Marker.Length + around);
        return (start > 0 ? "…" : "") + text[start..end].Replace('\n', ' ') + (end < text.Length ? "…" : "");
    }
}

public sealed class PersonalInfoLine
{
    public string Where { get; set; } = "";
    public string Text { get; set; } = "";
}
