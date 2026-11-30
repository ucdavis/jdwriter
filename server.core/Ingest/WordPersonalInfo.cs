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
///   - everything <see cref="PersonalInfo"/> finds in the body, headers and footers;
///   - email links (a mailto link keeps its text, which is cleaned like any other);
///   - the names Word records about the people who wrote and edited it: the document's author and
///     last editor, and the author of every tracked change and comment.
/// </summary>
public static class WordPersonalInfo
{
    /// <summary>
    /// The cleaned document, and how many details were removed from its text. The same array comes
    /// back when there was nothing to remove.
    /// </summary>
    public static (byte[] Bytes, int Removed) Remove(byte[] docx)
    {
        using var stream = new MemoryStream();
        stream.Write(docx);
        stream.Position = 0;

        int removed;
        bool changed;
        try
        {
            using var doc = WordprocessingDocument.Open(stream, true);
            var main = doc.MainDocumentPart;
            if (main?.Document is null)
            {
                return (docx, 0);
            }

            removed = 0;
            changed = false;
            var parts = new List<OpenXmlPart> { main };
            parts.AddRange(main.HeaderParts);
            parts.AddRange(main.FooterParts);
            if (main.WordprocessingCommentsPart is not null)
            {
                parts.Add(main.WordprocessingCommentsPart);
            }

            foreach (var part in parts)
            {
                var root = part.RootElement;
                if (root is null)
                {
                    continue;
                }

                var fromText = CleanParagraphs(root);
                var fromLinks = RemoveMailLinks(part, root);
                var fromAuthors = RemoveAuthors(root);
                removed += fromText;
                changed |= fromText + fromLinks + fromAuthors > 0;
            }

            if (main.WordprocessingPeoplePart is not null)
            {
                main.DeletePart(main.WordprocessingPeoplePart);
                changed = true;
            }

            var props = doc.PackageProperties;
            if (!string.IsNullOrEmpty(props.Creator) || !string.IsNullOrEmpty(props.LastModifiedBy))
            {
                props.Creator = "";
                props.LastModifiedBy = "";
                changed = true;
            }

            if (!changed)
            {
                return (docx, 0);
            }
        }
        catch (Exception ex) when (ex is OpenXmlPackageException or InvalidDataException or FileFormatException or System.Xml.XmlException)
        {
            // Not a document this can open. Nothing reads it as Word either (its import would have
            // failed), so it is left as it was.
            return (docx, 0);
        }

        return (stream.ToArray(), removed);
    }

    /// <summary>
    /// The paragraphs are cleaned as one text, one line per paragraph, so a label in one table cell
    /// still finds its value in the next. A changed paragraph keeps its first run's formatting.
    /// </summary>
    private static int CleanParagraphs(OpenXmlElement root)
    {
        var paragraphs = root.Descendants<Paragraph>().ToList();

        // A paragraph's own text: not that of a text box nested inside it, which is its own paragraph.
        var texts = paragraphs
            .Select(p => p.Descendants<Text>().Where(t => t.Ancestors<Paragraph>().First() == p).ToList())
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

        // Field codes: HYPERLINK "mailto:…".
        foreach (var code in root.Descendants<FieldCode>())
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

    /// <summary>Tracked changes and comments name their author ("w:author", "w:initials").</summary>
    private static int RemoveAuthors(OpenXmlElement root)
    {
        var count = 0;
        foreach (var element in root.Descendants().ToList())
        {
            foreach (var attr in element.GetAttributes())
            {
                var named = attr.LocalName == "author" || attr.LocalName == "initials";
                if (named && !string.IsNullOrEmpty(attr.Value))
                {
                    element.SetAttribute(new OpenXmlAttribute(attr.Prefix, attr.LocalName, attr.NamespaceUri, ""));
                    count++;
                }
            }
        }

        return count;
    }
}
