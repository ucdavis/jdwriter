using System.IO.Compression;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;

namespace Server.Core.Ingest;

/// <summary>
/// Removes personal details from a Word document's own bytes, so the original kept in the database
/// is as clean as the text read from it (decided 2026-11-30). The document stays a document: its
/// tables and layout are kept, so it can be re-read from its layout later.
///
/// What it removes:
///   - everything <see cref="PersonalInfo"/> finds in the body, headers, footers, footnotes,
///     endnotes, comments and building blocks — including text deleted under tracked changes, which
///     Word keeps in the file;
///   - email links and field codes (a mailto link keeps its text, which is cleaned like any other),
///     and the same in picture descriptions;
///   - the names Word records about people: the document's author, last editor and every other
///     document property, the author of every tracked change and comment, and a signature line's
///     suggested signer;
///   - the parts that can carry a name back in: custom properties, custom XML (a content control
///     bound to it is refilled from it when Word opens the file), the first-page thumbnail, and the
///     path of the template it was made from (often C:\Users\&lt;login&gt;\…).
///
/// It does not read images or embedded objects. A document it can't open, or one too large to
/// open safely, is refused with an <see cref="ExtractionException"/>: an original that can't be
/// checked is not kept.
/// </summary>
public static class WordPersonalInfo
{
    /// <summary>
    /// The XML of a job description is a few hundred kilobytes. A .docx is a zip, so a 20 MB upload
    /// can inflate to gigabytes, and opening it for editing builds every part in memory.
    /// </summary>
    private const long MaxXmlBytes = 25 * 1024 * 1024;

    /// <summary>Attributes that name a person outright: emptied.</summary>
    private static readonly HashSet<string> NameAttributes = new(StringComparer.Ordinal)
    {
        "author", "initials", "suggestedsigner", "suggestedsigner2", "suggestedsigneremail",
    };

    /// <summary>Attributes of free text — picture descriptions, field instructions: cleaned as text.</summary>
    private static readonly HashSet<string> TextAttributes = new(StringComparer.Ordinal)
    {
        "descr", "title", "instr",
    };

    private const string AttachedTemplate =
        "http://schemas.openxmlformats.org/officeDocument/2006/relationships/attachedTemplate";

    /// <summary>
    /// The cleaned document, and how many details were removed from its text. The same array comes
    /// back when there was nothing to remove.
    /// </summary>
    /// <exception cref="ExtractionException">It can't be opened, or is too large to open safely.</exception>
    public static (byte[] Bytes, int Removed) Remove(byte[] docx)
    {
        RefuseIfTooLarge(docx);

        using var stream = new MemoryStream();
        stream.Write(docx);
        stream.Position = 0;

        int removed;
        bool changed;
        try
        {
            using var doc = WordprocessingDocument.Open(stream, true, new OpenSettings { MaxCharactersInPart = 20_000_000 });
            var main = doc.MainDocumentPart;
            if (main?.Document is null)
            {
                throw new ExtractionException("This Word document has no body, so it can't be checked for personal details.");
            }

            removed = 0;
            changed = false;
            var parts = new List<OpenXmlPart> { main };
            parts.AddRange(main.HeaderParts);
            parts.AddRange(main.FooterParts);
            AddIfPresent(parts, main.WordprocessingCommentsPart);
            AddIfPresent(parts, main.FootnotesPart);
            AddIfPresent(parts, main.EndnotesPart);
            AddIfPresent(parts, main.GlossaryDocumentPart);

            foreach (var part in parts)
            {
                var root = part.RootElement;
                if (root is null)
                {
                    continue;
                }

                var fromText = CleanParagraphs<Text>(root) + CleanParagraphs<DeletedText>(root) + CleanFieldCodes(root);
                var fromLinks = RemoveMailLinks(part, root);
                var fromAttributes = CleanAttributes(root);
                var fromBindings = RemoveDataBindings(root);
                removed += fromText;
                changed |= fromText + fromLinks + fromAttributes + fromBindings > 0;
            }

            changed |= RemoveParts(doc, main);
            changed |= ClearProperties(doc);

            if (!changed)
            {
                return (docx, 0);
            }
        }
        catch (Exception ex) when (ex is OpenXmlPackageException or InvalidDataException or FileFormatException or System.Xml.XmlException)
        {
            throw new ExtractionException("This Word document can't be opened to check it for personal details.");
        }

        return (stream.ToArray(), removed);
    }

    /// <summary>Refused before it is opened: the sizes a zip declares for its XML parts.</summary>
    private static void RefuseIfTooLarge(byte[] docx)
    {
        long xml = 0;
        try
        {
            using var zip = new ZipArchive(new MemoryStream(docx), ZipArchiveMode.Read);
            foreach (var entry in zip.Entries)
            {
                if (entry.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)
                    || entry.FullName.EndsWith(".rels", StringComparison.OrdinalIgnoreCase))
                {
                    xml += entry.Length;
                }
            }
        }
        catch (InvalidDataException)
        {
            throw new ExtractionException("This Word document can't be opened to check it for personal details.");
        }

        if (xml > MaxXmlBytes)
        {
            throw new ExtractionException("This Word document is too large to check for personal details.");
        }
    }

    private static void AddIfPresent(List<OpenXmlPart> parts, OpenXmlPart? part)
    {
        if (part is not null)
        {
            parts.Add(part);
        }
    }

    /// <summary>
    /// The paragraphs are cleaned as one text, one line per paragraph, so a label in one table cell
    /// still finds its value in the next. A changed paragraph keeps its first run's formatting.
    /// Run once for the text shown and once for text deleted under tracked changes.
    /// </summary>
    private static int CleanParagraphs<T>(OpenXmlElement root)
        where T : TextType
    {
        var paragraphs = root.Descendants<Paragraph>().ToList();

        // A paragraph's own text: not that of a text box nested inside it, which is its own paragraph.
        var texts = paragraphs
            .Select(p => p.Descendants<T>().Where(t => t.Ancestors<Paragraph>().First() == p).ToList())
            .ToList();
        var lines = texts.Select(ts => string.Concat(ts.Select(t => t.Text))).ToList();

        var cleaned = PersonalInfo.Remove(string.Join('\n', lines));
        var removed = cleaned.Removed;
        var newLines = cleaned.Text.Split('\n');
        if (newLines.Length != lines.Count)
        {
            // A match ran across two paragraphs; clean each on its own instead.
            removed = 0;
            newLines = new string[lines.Count];
            for (var i = 0; i < lines.Count; i++)
            {
                var one = PersonalInfo.Remove(lines[i]);
                removed += one.Removed;
                newLines[i] = one.Text;
            }
        }

        for (var i = 0; i < lines.Count; i++)
        {
            if (newLines[i] == lines[i] || texts[i].Count == 0)
            {
                continue;
            }

            texts[i][0].Text = newLines[i];
            texts[i][0].Space = SpaceProcessingModeValues.Preserve;
            foreach (var rest in texts[i].Skip(1))
            {
                rest.Text = "";
            }
        }

        return removed;
    }

    /// <summary>Field codes, shown and deleted: HYPERLINK "mailto:…".</summary>
    private static int CleanFieldCodes(OpenXmlElement root)
    {
        var removed = 0;
        foreach (var code in root.Descendants<FieldCode>().Cast<TextType>().Concat(root.Descendants<DeletedFieldCode>()))
        {
            var one = PersonalInfo.Remove(code.Text);
            if (one.Removed > 0)
            {
                code.Text = one.Text;
                removed += one.Removed;
            }
        }

        return removed;
    }

    /// <summary>An email link's address lives in the part's relationships: drop it, keep the link's text.</summary>
    private static int RemoveMailLinks(OpenXmlPart part, OpenXmlElement root)
    {
        var mail = part.HyperlinkRelationships
            .Where(r => r.Uri.ToString().StartsWith("mailto:", StringComparison.OrdinalIgnoreCase))
            .ToList();
        if (mail.Count == 0)
        {
            return 0;
        }

        var ids = mail.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var link in root.Descendants<Hyperlink>().Where(h => h.Id?.Value != null && ids.Contains(h.Id.Value)).ToList())
        {
            foreach (var child in link.ChildElements.ToList())
            {
                child.Remove();
                link.InsertBeforeSelf(child);
            }

            link.Remove();
        }

        foreach (var rel in mail)
        {
            part.DeleteReferenceRelationship(rel);
        }

        return mail.Count;
    }

    /// <summary>
    /// Tracked changes and comments name their author ("w:author", "w:initials"), and a signature
    /// line its signer. Picture descriptions and simple fields ("w:instr") are cleaned as text.
    /// </summary>
    private static int CleanAttributes(OpenXmlElement root)
    {
        var count = 0;
        foreach (var element in root.Descendants().ToList())
        {
            foreach (var attr in element.GetAttributes())
            {
                if (string.IsNullOrEmpty(attr.Value))
                {
                    continue;
                }

                string? value = null;
                if (NameAttributes.Contains(attr.LocalName))
                {
                    value = "";
                }
                else if (TextAttributes.Contains(attr.LocalName))
                {
                    var one = PersonalInfo.Remove(attr.Value);
                    if (one.Removed > 0)
                    {
                        value = one.Text;
                    }
                }

                if (value != null)
                {
                    element.SetAttribute(new OpenXmlAttribute(attr.Prefix, attr.LocalName, attr.NamespaceUri, value));
                    count++;
                }
            }
        }

        return count;
    }

    /// <summary>A content control bound to custom XML: unbound, so it keeps its cleaned text.</summary>
    private static int RemoveDataBindings(OpenXmlElement root)
    {
        var bindings = root.Descendants<DataBinding>().ToList();
        foreach (var binding in bindings)
        {
            binding.Remove();
        }

        return bindings.Count;
    }

    /// <summary>The parts that can carry a name and that nothing here reads.</summary>
    private static bool RemoveParts(WordprocessingDocument doc, MainDocumentPart main)
    {
        var changed = false;
        if (main.WordprocessingPeoplePart is not null)
        {
            main.DeletePart(main.WordprocessingPeoplePart);
            changed = true;
        }

        if (main.CustomXmlParts.Any())
        {
            main.DeleteParts(main.CustomXmlParts.ToList());
            changed = true;
        }

        if (doc.CustomFilePropertiesPart is not null)
        {
            doc.DeletePart(doc.CustomFilePropertiesPart);
            changed = true;
        }

        if (doc.ThumbnailPart is not null)
        {
            doc.DeletePart(doc.ThumbnailPart);
            changed = true;
        }

        var settings = main.DocumentSettingsPart;
        if (settings is not null)
        {
            foreach (var rel in settings.ExternalRelationships.Where(r => r.RelationshipType == AttachedTemplate).ToList())
            {
                settings.DeleteExternalRelationship(rel);
                changed = true;
            }

            foreach (var template in settings.Settings?.Descendants<AttachedTemplate>().ToList() ?? [])
            {
                template.Remove();
                changed = true;
            }
        }

        return changed;
    }

    /// <summary>Every document property is emptied: none is read here, and any can name a person.</summary>
    private static bool ClearProperties(WordprocessingDocument doc)
    {
        var changed = false;
        var props = doc.PackageProperties;
        string?[] values =
        [
            props.Creator, props.LastModifiedBy, props.Title, props.Subject, props.Description,
            props.Keywords, props.Category, props.ContentStatus, props.Identifier,
        ];
        if (values.Any(v => !string.IsNullOrEmpty(v)))
        {
            props.Creator = "";
            props.LastModifiedBy = "";
            props.Title = "";
            props.Subject = "";
            props.Description = "";
            props.Keywords = "";
            props.Category = "";
            props.ContentStatus = "";
            props.Identifier = "";
            changed = true;
        }

        var app = doc.ExtendedFilePropertiesPart?.Properties;
        if (app is not null)
        {
            if (app.Manager is not null)
            {
                app.Manager.Remove();
                changed = true;
            }

            if (app.Company is not null)
            {
                app.Company.Remove();
                changed = true;
            }
        }

        return changed;
    }
}
