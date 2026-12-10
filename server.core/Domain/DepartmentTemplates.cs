namespace Server.Core.Domain;

/// <summary>
/// A department's own version of a class's envelope (decided 2026-12-10): built only from the JDs
/// one department of one unit filed under the class, so what that department always needs — the
/// licenses of a clinical specialty, say — is part of its starting point instead of an addition the
/// envelope check questions every time. "Med: Int Med Cardiology" under Clinical Nurse 2.
///
/// Only the envelope differs. Grade, FLSA status, bargaining unit and every other fixed attribute
/// stay the class's: a department template is a way to write the class, not a class of its own.
///
/// An admin creates one from the groups that qualify (<see cref="Profiles.DepartmentTemplates"/>),
/// and rebuilds it when more of the department's JDs come in. Not carried in an environment
/// package: it is built from the environment's own corpus.
/// </summary>
public class DepartmentTemplate
{
    public int Id { get; set; }

    public int ClassProfileId { get; set; }
    public ClassProfile? ClassProfile { get; set; }

    /// <summary>The UCPath business unit, as the JDs state it: "DVMED", "DVCMP".</summary>
    public string BusinessUnit { get; set; } = "";

    /// <summary>The department, in readable case: "Int Med Cardiology".</summary>
    public string Department { get; set; } = "";

    /// <summary>How many of the department's JDs it was built from.</summary>
    public int JdCount { get; set; }

    /// <summary>
    /// The envelope, as JSON in the shape of <see cref="JobEnvelope"/>. Read-only once built — never
    /// edited by hand — so it is kept whole rather than as rows. Cleaned of personal details on every
    /// save like any other envelope (<see cref="Ingest.StoredPersonalInfo"/>).
    /// </summary>
    public string EnvelopeJson { get; set; } = "";

    public EnvelopeSource EnvelopeSource { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}
