import { Badge, Card, Eyebrow, PageHeader } from '@/shared/ui/primitives.tsx';
import { usePageTitle } from '@/shared/ui/usePageTitle.ts';
import { StandardDetail } from '@/features/build/StandardDetail.tsx';
import { SiteNote } from '@/shared/ui/SiteNote.tsx';
import { useState } from 'react';
import { BuildFlow } from '@/features/build/BuildFlow.tsx';
import { ArchivePicker } from '@/features/build/ArchivePicker.tsx';
import { asDraftState } from '@/features/build/useBuildState.ts';
import { savedJdQueryOptions } from '@/queries/jds.ts';
import { useQuery } from '@tanstack/react-query';
import { classProfileQueryOptions, useClassProfile } from '@/queries/classes.ts';
import { useIsAdmin } from '@/shared/ui/AppShell.tsx';
import { createFileRoute, Link } from '@tanstack/react-router';
import type { ClassProfileResponse, Distribution, EnvelopeSource, SavedJd } from '@/lib/contracts.ts';
import type { RouterContext } from '@/main.tsx';

type ClassSearch = { dept?: number; draft?: number; jd?: number };

/** The department template to build from: the link's, else the one a draft of this class was written from. */
const templateOf = (slug: string, dept: number | undefined, saved: SavedJd | null | undefined): number | null =>
  dept ?? (saved && saved.slug === slug ? (saved.departmentTemplateId ?? null) : null);

const positiveId = (v: unknown): number | undefined => {
  const n = Number(v);
  return Number.isInteger(n) && n > 0 ? n : undefined;
};

// Route options must follow TanStack Router's order (search validation before loader deps
// before the loader) for its type inference, which outranks alphabetical key sorting.
/* eslint-disable perfectionist/sort-objects */
export const Route = createFileRoute('/(authenticated)/class/$slug')({
  // ?draft=<id> continues a saved JD instead of starting from the envelope. ?jd=<id> is a shared
  // link to one of the class's JDs: its preview opens, ready to work from. ?dept=<id> builds from a
  // department template; a draft written from one reopens on it without it.
  validateSearch: (search: Record<string, unknown>): ClassSearch => {
    const dept = positiveId(search.dept);
    const draft = positiveId(search.draft);
    const jd = positiveId(search.jd);
    return { ...(dept ? { dept } : {}), ...(draft ? { draft } : {}), ...(jd ? { jd } : {}) };
  },
  loaderDeps: ({ search }) => ({ dept: search.dept, draft: search.draft }),
  loader: async ({
    context,
    deps,
    params,
  }: {
    context: RouterContext;
    deps: { dept?: number; draft?: number };
    params: { slug: string };
  }) => {
    const saved = deps.draft ? await context.queryClient.ensureQueryData(savedJdQueryOptions(deps.draft)) : null;
    await context.queryClient.ensureQueryData(
      classProfileQueryOptions(params.slug, templateOf(params.slug, deps.dept, saved))
    );
  },
  component: ClassPage,
});
/* eslint-enable perfectionist/sort-objects */

/** A tri-state consensus reads as Yes / No / Not specified, never as a bare false. */
const triStateLabel = (d: Distribution): string =>
  d.consensus === 'true' ? 'Yes' : d.consensus === 'false' ? 'No' : 'Not specified';

/**
 * Where the envelope came from, in an author's terms: how many real job descriptions it was built
 * from. (How it was synthesized is a back-end concern; the evidence behind it is not.)
 */
const sourceBadge = (
  source: EnvelopeSource | null,
  corpusSize: number
): { label: string; tone: 'muted' | 'purple' | 'teal' | 'yellow' } => {
  const built = `Built from ${corpusSize} job description${corpusSize === 1 ? '' : 's'}`;
  switch (source) {
    case 'standard':
      return { label: 'Built from the job standard (no JDs yet)', tone: 'yellow' };
    case 'manual':
      return { label: `${built} · edited by HR`, tone: 'teal' };
    default:
      return { label: built, tone: 'purple' };
  }
};

function ClassPage() {
  const { slug } = Route.useParams();
  const { dept, draft: draftId } = Route.useSearch();
  const { data: saved } = useQuery({ ...savedJdQueryOptions(draftId ?? 0), enabled: draftId != null });
  // Only a draft of THIS class resumes here; anything else starts fresh from the envelope.
  const draft =
    draftId != null && saved && saved.slug === slug
      ? { id: draftId, state: asDraftState(saved.draftState) }
      : null;
  const { data: profile } = useClassProfile(slug, templateOf(slug, dept, saved));
  const isAdmin = useIsAdmin();
  usePageTitle(profile ? `${profile.title} · Build a JD` : 'Build a JD');

  if (!profile) {
    return null;
  }

  const envelope = profile.envelope;
  const template = profile.departmentTemplate ?? null;
  const source = template
    ? { label: `${template.label} template · built from ${template.jdCount} job descriptions`, tone: 'teal' as const }
    : sourceBadge(profile.envelopeSource, profile.corpusSize);

  return (
    <>
      <PageHeader
        back={{ label: 'Back to start', to: '/' }}
        eyebrow={template ? `Department template · ${template.label}` : undefined}
        title={profile.title}
      />

      {envelope ? (
        <BuildFlow
          departmentTemplateId={template?.id ?? null}
          draft={draft}
          envelope={{
            certs: envelope.requiredCertifications,
            education: envelope.education,
            minKSA: envelope.minQualifications,
            prefKSA: envelope.prefQualifications,
            responsibilities: envelope.keyResponsibilities,
            summary: envelope.summary,
            workEnvironment: envelope.workEnvironment,
            workExperience: envelope.workExperience,
          }}
          key={`${draft ? `draft-${draft.id}` : 'fresh'}-${template?.id ?? 'class'}`}
          overview={<EnvelopeOverview isAdmin={isAdmin} profile={profile} source={source} />}
          role={{ cannotSupervise: profile.cannotSupervise ?? null, supervisory: profile.isSupervisory ?? false }}
          slug={profile.slug}
          title={profile.title}
        />
      ) : (
        <Card className="p-6">
          <p className="text-base text-base-content/70">
            This class has no envelope yet, so there is nothing to tailor. Ingest its JDs
            or bootstrap it from an official standard on the back end first.
          </p>
        </Card>
      )}
    </>
  );
}

/**
 * The envelope at a glance, kept short so the duties start above the fold: the job standard and the out-of-envelope signals behind toggles, and the class facts in a compact row.
 */
const EnvelopeOverview = ({
  isAdmin,
  profile,
  source,
}: {
  isAdmin: boolean;
  profile: ClassProfileResponse;
  source: ReturnType<typeof sourceBadge>;
}) => {
  // A shared link (?jd=<id>) opens that JD's preview; closing it drops the ?jd so a reload doesn't reopen it.
  const { jd: sharedJd } = Route.useSearch();
  const navigate = Route.useNavigate();
  const [showStandard, setShowStandard] = useState(false);
  const [showOutside, setShowOutside] = useState(false);
  const envelope = profile.envelope;
  const outside = envelope?.outOfEnvelope ?? [];

  return (
    <Card className="p-5">
      {/* The class's summary is in the build itself, where the author can rewrite it. */}
      <SiteNote site={profile.site} siteTwins={profile.siteTwins} />

      <Eyebrow>Class facts</Eyebrow>
      <dl className="mt-1 flex flex-wrap gap-x-6 gap-y-2 text-base" data-testid="envelope-facts">
        <FactChip label="UC job code" value={profile.ucJobCode} />
        <FactChip label="Salary grade" value={profile.salaryGrade.consensus ?? '—'} />
        <FactChip label="FLSA" value={profile.flsaStatus.consensus ?? '—'} />
        <FactChip label="Bargaining unit" value={profile.bargainingUnit ?? profile.unionCode.consensus ?? '—'} />
        <FactChip label="Outdoors >50%" value={triStateLabel(profile.worksOutdoorsOver50pct)} />
      </dl>

      <div className="mt-4 flex flex-wrap items-center gap-x-6 gap-y-2">
        {profile.standard ? (
          <label className="flex cursor-pointer items-center gap-2 text-base font-semibold">
            <input
              checked={showStandard}
              className="toggle toggle-primary toggle-sm"
              onChange={() => setShowStandard((v) => !v)}
              type="checkbox"
            />
            Show the job standard
          </label>
        ) : null}
        {outside.length > 0 ? (
          <label className="flex cursor-pointer items-center gap-2 text-base font-semibold">
            <input
              checked={showOutside}
              className="toggle toggle-warning toggle-sm"
              onChange={() => setShowOutside((v) => !v)}
              type="checkbox"
            />
            Show what&apos;s outside this envelope
          </label>
        ) : null}
        {profile.departmentTemplate ? (
          // A department template's JDs are a few of the class's; the class's list stays with the class's template.
          <span className="flex flex-wrap items-center gap-x-3 gap-y-1">
            <Badge tone={source.tone}>{source.label}</Badge>
            <Link className="text-base font-semibold text-primary hover:underline" params={{ slug: profile.slug }} to="/class/$slug">
              Use the class&apos;s template instead
            </Link>
          </span>
        ) : (
        <ArchivePicker
          label={source.label}
          onClose={() => {
            if (sharedJd != null) {
              void navigate({ replace: true, search: (prev: ClassSearch) => ({ ...prev, jd: undefined }) });
            }
          }}
          openJd={sharedJd}
          slug={profile.slug}
          tone={source.tone}
        />
        )}
      </div>

      <DepartmentTemplates profile={profile} />

      {showStandard && profile.standard ? (
        <div className="mt-4">
          <StandardDetail standard={profile.standard} />
          {/* The standard's detail page is part of the back end, so only admins get the link. */}
          {isAdmin ? (
            <Link
              className="mt-2 inline-block text-base font-semibold text-info-ink hover:underline"
              params={{ slug: profile.slug }}
              to="/backend/standard/$slug"
            >
              → Open the standard in the back end
            </Link>
          ) : null}
        </div>
      ) : null}

      {showOutside ? (
        <div className="mt-4 rounded-lg border border-warning/30 bg-warning/5 p-3.5" data-testid="outside-envelope">
          <div className="text-sm font-semibold uppercase tracking-wide text-warning-ink">
            Not part of this class — work like this suggests a different class
          </div>
          <ul className="mt-2 space-y-1">
            {outside.map((o) => (
              <li className="flex gap-2 text-base text-base-content/75" key={o}>
                <span className="text-warning-ink">⚠</span>
                <span>{o}</span>
              </li>
            ))}
          </ul>
        </div>
      ) : null}
    </Card>
  );
};

/**
 * The class's department templates (decided 2026-12-10): its envelope built only from one
 * department's JDs, with what that department always requires — a specialty's licenses — already
 * in it. Offered here, by unit (Med first), below how many JDs the envelope was built from; the one
 * being built from is marked, and the class's own template is a link away.
 */
const DepartmentTemplates = ({ profile }: { profile: ClassProfileResponse }) => {
  const templates = profile.departmentTemplates ?? [];
  if (templates.length === 0) {
    return null;
  }

  const current = profile.departmentTemplate?.id ?? null;
  const units = [...new Set(templates.map((t) => t.unitName))];

  return (
    <div className="mt-4 border-t border-base-300 pt-4" data-testid="department-templates">
      <Eyebrow>Department templates</Eyebrow>
      <p className="mt-1 text-base text-base-content/70">
        Built only from one department&apos;s job descriptions, so what it always requires — its licenses, for
        one — is already there. Pick yours if it&apos;s listed.
      </p>
      <ul className="mt-2 space-y-1">
        {units.map((unit) => (
          <li className="text-base" key={unit}>
            <span className="font-semibold">{unit}:</span>{' '}
            {templates
              .filter((t) => t.unitName === unit)
              .map((t, i) => (
                <span key={t.id}>
                  {i > 0 ? ' · ' : ''}
                  {t.id === current ? (
                    <span aria-current="page" className="font-semibold">
                      {t.label} ({t.jdCount} JDs)
                    </span>
                  ) : (
                    <Link
                      className="font-semibold text-primary hover:underline"
                      params={{ slug: profile.slug }}
                      search={{ dept: t.id }}
                      to="/class/$slug"
                    >
                      {t.label}
                    </Link>
                  )}
                  {t.id === current ? null : <span className="text-base-content/70"> ({t.jdCount} JDs)</span>}
                </span>
              ))}
          </li>
        ))}
      </ul>
    </div>
  );
};

const FactChip = ({ label, value }: { label: string; value: string }) => (
  <div className="flex gap-1.5">
    <dt className="text-base-content/70">{label}</dt>
    <dd className="font-semibold tnum">{value}</dd>
  </div>
);
