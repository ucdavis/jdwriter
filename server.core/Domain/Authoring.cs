namespace Server.Core.Domain;

/// <summary>
/// A finished job description produced by the authoring flow — the system's actual output.
/// Structure mirrors the HRTMS/JDXpert format so it can be handed back to HR directly.
/// </summary>
public class AuthoredJd
{
    public int Id { get; set; }

    /// <summary>The class this was authored against.</summary>
    public int ClassProfileId { get; set; }
    public ClassProfile? ClassProfile { get; set; }

    public string Title { get; set; } = "";
    public string WorkingTitle { get; set; } = "";
    public string Department { get; set; } = "";

    /// <summary>
    /// The department's UCPath code ("030003"), entered or filled from the department picked. One
    /// code is one department however its name is spelled, so it is what the department list
    /// merges on (decided 2026-12-10).
    /// </summary>
    public string DepartmentCode { get; set; } = "";
    public string UcJobCode { get; set; } = "";

    /// <summary>
    /// Fixed attributes carried from the class standard. Nullable because a class bootstrapped
    /// without a standard has no authoritative value to copy, and inventing one would be worse
    /// than leaving it blank.
    /// </summary>
    public string? SalaryGrade { get; set; }
    public string? FlsaStatus { get; set; }
    public string? BargainingUnit { get; set; }

    public bool? Supervises { get; set; }
    public int? SupervisesCount { get; set; }
    public bool? Leads { get; set; }

    public string JobSummary { get; set; } = "";

    /// <summary>The author wrote their own summary in place of the class's.</summary>
    public bool SummaryEdited { get; set; }

    // ---- provenance
    public int? CreatedByUserId { get; set; }
    public AppUser? CreatedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>
    /// Names this JD's corpus copy in every environment (<see cref="Ingest.CorpusNames.Authored"/>),
    /// so the copy keeps its identity when it travels in an environment package; the row id doesn't.
    /// </summary>
    public Guid CorpusKey { get; set; } = Guid.NewGuid();

    /// <summary>
    /// The department template it was written from (<see cref="DepartmentTemplate"/>), or null for the
    /// class's own envelope. Reopening the draft opens the same template.
    /// </summary>
    public int? DepartmentTemplateId { get; set; }
    public DepartmentTemplate? DepartmentTemplate { get; set; }

    /// <summary>
    /// Set while the author shares this JD by link (<see cref="Jd.JdSharing"/>): any approved author
    /// who has the link may read it and start their own draft from it. Null when not shared. Not
    /// carried in an environment package — a link belongs to the environment it was made in.
    /// </summary>
    public Guid? ShareKey { get; set; }

    /// <summary>Ready only when the time is fully allocated. See <see cref="AuthoredJdStatus"/>.</summary>
    public AuthoredJdStatus Status { get; set; }

    /// <summary>Percent of time not accounted for at save time; non-zero exactly when Draft.</summary>
    public int UnallocatedPct { get; set; }

    /// <summary>The author's free-text notes to HR, as entered in the build.</summary>
    public string Notes { get; set; } = "";

    /// <summary>
    /// How the class's envelope had been produced when this JD was written against it. A JD written
    /// against a standard-derived or hand-edited envelope is different evidence from one written
    /// against a corpus-learned envelope, and re-mapping envelopes from saved JDs needs to know.
    /// </summary>
    public EnvelopeSource? EnvelopeSource { get; set; }

    /// <summary>The envelope check's verdict on the author's additions, as the build reached it.</summary>
    public Server.Core.Jd.EnvelopeVerdict? EnvelopeVerdict { get; set; }

    /// <summary>
    /// The build screen exactly as the author left it — every kept, dropped and added item — as
    /// the client's own JSON, so a draft (or a finished JD) can be reopened and continued. Opaque
    /// to the server, which only checks that it is JSON and not oversized.
    /// </summary>
    public string? DraftState { get; set; }

    /// <summary>When it was last assembled into a finished JD; null for a draft saved before that.</summary>
    public DateTimeOffset? AssembledAt { get; set; }

    /// <summary>Whether a copy of this JD is in the class's corpus.</summary>
    public bool InCorpus { get; set; }

    /// <summary>Why it is or is not in the corpus, for the author and for admins.</summary>
    public string CorpusNote { get; set; } = "";

    public List<AuthoredJdResponsibility> KeyResponsibilities { get; set; } = [];
    public List<AuthoredJdListItem> Items { get; set; } = [];
    public List<ComplianceEdit> ComplianceEdits { get; set; } = [];
}

/// <summary>A key responsibility of an authored JD.</summary>
public class AuthoredJdResponsibility
{
    public int Id { get; set; }
    public int AuthoredJdId { get; set; }
    public AuthoredJd? AuthoredJd { get; set; }

    public int Ordinal { get; set; }
    public string FunctionName { get; set; } = "";

    /// <summary>
    /// Percent of time, exactly as the author allocated it — never rescaled.
    ///
    /// These must sum to 100 on a finished JD, and unlike the corpus that is enforced rather than
    /// observed. But it is enforced by REFUSING to persist an under- or over-allocated draft, not
    /// by recomputing: rescaling would silently move a number the author chose, publishing a kept
    /// 50% as 71% with nobody told. The shortfall is surfaced as
    /// <c>AssembledJd.UnallocatedPct</c> and the author reallocates it.
    ///
    /// Contrast the corpus, where six real JDs range from 0 to 200 and are stored exactly as the
    /// HRTMS export stated them.
    /// </summary>
    public int PctTime { get; set; }

    public List<AuthoredJdDuty> Duties { get; set; } = [];
}

/// <summary>A duty bullet on an authored JD.</summary>
public class AuthoredJdDuty : ITextItem
{
    public int Id { get; set; }
    public int AuthoredJdResponsibilityId { get; set; }
    public AuthoredJdResponsibility? AuthoredJdResponsibility { get; set; }

    public int Ordinal { get; set; }
    public string Text { get; set; } = "";
}

/// <summary>One line of an authored JD's list-valued sections.</summary>
public class AuthoredJdListItem : ITextItem
{
    public int Id { get; set; }
    public int AuthoredJdId { get; set; }
    public AuthoredJd? AuthoredJd { get; set; }

    public AuthoredJdListKind Kind { get; set; }
    public int Ordinal { get; set; }
    public string Text { get; set; } = "";
}

/// <summary>
/// One entry in the compliance audit trail: what was changed, by what, and why. This exists so a
/// rewrite is reviewable rather than silent — an analyst has to be able to see that a duty was
/// reworded and on whose authority.
/// </summary>
public class ComplianceEdit
{
    public int Id { get; set; }
    public int AuthoredJdId { get; set; }
    public AuthoredJd? AuthoredJd { get; set; }

    public int Ordinal { get; set; }

    /// <summary>Where the edit landed, e.g. "keyResponsibilities[2].duties[0]".</summary>
    public string Section { get; set; } = "";

    public ComplianceEditSource Source { get; set; }
    public string Before { get; set; } = "";
    public string After { get; set; } = "";
    public string Reason { get; set; } = "";
}

/// <summary>
/// A deterministic compliance rule applied during assembly, before any model call. Kept in the
/// database rather than in code so HR can adjust policy language without a deployment.
/// </summary>
public class ComplianceRule
{
    public int Id { get; set; }

    /// <summary>Stable identifier used in the audit trail. Unique.</summary>
    public string Key { get; set; } = "";

    public string Pattern { get; set; } = "";
    public string Replacement { get; set; } = "";
    public string Reason { get; set; } = "";
    public bool Enabled { get; set; } = true;

    /// <summary>When the rule last changed; stamped on save. Newer wins in a package.</summary>
    public DateTimeOffset? UpdatedAt { get; set; }
}
