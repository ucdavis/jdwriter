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
///     dropped items and envelopes;
///   - the originals kept as bytes (<see cref="CorpusUpload.Content"/>).
///
/// What is not: JDs being written in the app (an author's own words, which they see and edit),
/// and the official standards.
/// </summary>
public static class StoredPersonalInfo
{
    /// <summary>Records that the one-time sweep of what was stored earlier has run.</summary>
    public const string SweptSetting = "personal-info-removed";

    /// <summary>Raise when the remover finds more, so stored data is swept again.</summary>
    public const string SweptVersion = "1";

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
                CleanOriginal(upload);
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
        if (jd != null)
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

    /// <summary>Clean a kept original in place. Returns whether its bytes changed.</summary>
    public static bool CleanOriginal(CorpusUpload upload)
    {
        var bytes = CleanOriginal(upload.FileName, upload.Source, upload.Content);
        if (ReferenceEquals(bytes, upload.Content))
        {
            return false;
        }

        upload.Content = bytes;
        upload.SizeBytes = bytes.Length;
        return true;
    }

    /// <summary>
    /// An original as it may be kept: a Word document cleaned in place; a PDF replaced by the text
    /// read from it, cleaned (a PDF can't be edited, and names its author in its metadata); an
    /// HTML export or text cleaned as text. The same array comes back when nothing changed.
    /// </summary>
    public static byte[] CleanOriginal(string fileName, CorpusUploadSource source, byte[] content)
    {
        if (content.Length == 0)
        {
            return content;
        }

        if (source == CorpusUploadSource.Document && fileName.EndsWith(".docx", StringComparison.OrdinalIgnoreCase))
        {
            return WordPersonalInfo.Remove(content).Bytes;
        }

        if (IsPdf(content))
        {
            try
            {
                var text = TextExtractor.Extract(content, fileName, "application/pdf").Text;
                return Encoding.UTF8.GetBytes(PersonalInfo.Remove(text).Text);
            }
            catch (ExtractionException)
            {
                // Unreadable, so it can't be checked: it is not kept. Nothing re-reads a PDF.
                return [];
            }
        }

        string decoded;
        using (var reader = new StreamReader(new MemoryStream(content), Encoding.UTF8, detectEncodingFromByteOrderMarks: true))
        {
            decoded = reader.ReadToEnd();
        }

        var cleaned = PersonalInfo.Remove(decoded);
        return cleaned.Removed == 0 ? content : Encoding.UTF8.GetBytes(cleaned.Text);
    }

    private static bool IsPdf(byte[] content) =>
        content.Length >= 5 && content[0] == '%' && content[1] == 'P' && content[2] == 'D' && content[3] == 'F' && content[4] == '-';

    /// <summary>
    /// Clean what was stored before personal details were removed on the way in: every kept
    /// original and every JD text line. Run once per <see cref="SweptVersion"/> at startup; running
    /// it again changes nothing. Returns counts only; nothing it removes is logged.
    /// </summary>
    public static async Task<(int Originals, int Records)> RemoveStoredAsync(AppDbContext db, CancellationToken ct = default)
    {
        // One original at a time: together they are the largest thing in the database.
        var originals = 0;
        var ids = await db.CorpusUploads.Select(u => u.Id).OrderBy(id => id).ToListAsync(ct);
        foreach (var id in ids)
        {
            var upload = await db.CorpusUploads.SingleAsync(u => u.Id == id, ct);
            if (CleanOriginal(upload))
            {
                originals++;
                await db.SaveChangesAsync(ct);
            }

            db.ChangeTracker.Clear();
        }

        var records = 0;
        records += await SweepAsync(db.JobDescriptions, ct);
        records += await SweepAsync(db.JdResponsibilities, ct);
        records += await SweepAsync(db.JdDuties, ct);
        records += await SweepAsync(db.JdQualificationItems, ct);
        records += await SweepAsync(db.ProfileFunctionSampleDuties, ct);
        records += await SweepAsync(db.ProfileQualItems, ct);
        records += await SweepAsync(db.ProfileDroppedItems, ct);
        records += await SweepAsync(db.ConsolidatedFunctionMembers, ct);
        records += await SweepAsync(db.ConsolidatedFunctionSampleDuties, ct);
        records += await SweepAsync(db.ConsolidatedQualMembers, ct);
        records += await SweepAsync(db.EnvelopeDuties, ct);
        records += await SweepAsync(db.EnvelopeListItems, ct);
        return (originals, records);

        async Task<int> SweepAsync<T>(DbSet<T> set, CancellationToken token) where T : class
        {
            var changed = 0;
            foreach (var row in await set.ToListAsync(token))
            {
                if (Clean(row) > 0)
                {
                    changed++;
                }
            }

            await db.SaveChangesAsync(token);
            db.ChangeTracker.Clear();
            return changed;
        }
    }
}
