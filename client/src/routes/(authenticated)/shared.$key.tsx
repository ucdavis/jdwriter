import { Card, Eyebrow, PageHeader, SlowNote } from '@/shared/ui/primitives.tsx';
import { usePageTitle } from '@/shared/ui/usePageTitle.ts';
import { messageOf } from '@/features/browse/NlIntake.tsx';
import { sharedJdQueryOptions, useCopySharedJd } from '@/queries/jds.ts';
import { useQuery } from '@tanstack/react-query';
import { createFileRoute, useNavigate } from '@tanstack/react-router';

export const Route = createFileRoute('/(authenticated)/shared/$key')({
  component: SharedJdPage,
});

/**
 * A JD a colleague shared by link (decided 2026-12-10): its text, to read, and to work from as your
 * own draft. Nothing about who wrote it, and their notes to HR are never shown.
 */
function SharedJdPage() {
  const { key } = Route.useParams();
  const { data: jd, error, isPending } = useQuery({ ...sharedJdQueryOptions(key), retry: false });
  const copy = useCopySharedJd(key);
  const navigate = useNavigate();
  usePageTitle(jd ? `${jd.workingTitle} · Shared JD` : 'Shared JD');

  if (isPending) {
    return null;
  }

  if (!jd) {
    return (
      <>
        <PageHeader back={{ label: 'Back to start', to: '/' }} title="Shared job description" />
        <Card className="p-6">
          <p className="text-base" role="alert">
            {messageOf(error)}
          </p>
        </Card>
      </>
    );
  }

  const workFrom = () =>
    copy.mutate(undefined, {
      onSuccess: (r) => void navigate({ params: { slug: r.slug }, search: { draft: r.authoredJdId }, to: '/class/$slug' }),
    });

  return (
    <>
      <PageHeader
        back={{ label: 'Back to start', to: '/' }}
        eyebrow={`Shared with you · ${jd.classTitle} (${jd.ucJobCode})`}
        title={jd.workingTitle}
      />

      <Card className="mb-5 p-5">
        <p className="text-base">
          Working from it saves a copy as your own draft in {jd.classTitle}, to change as you need and check
          like any other JD. The shared JD stays as it is.
        </p>
        {copy.error ? (
          <p className="mt-2 text-sm text-error" role="alert">
            {messageOf(copy.error)}
          </p>
        ) : null}
        <div className="mt-3 flex flex-wrap items-center gap-2">
          <button className="btn btn-primary" disabled={copy.isPending} onClick={workFrom} type="button">
            {copy.isPending ? 'Saving your copy…' : 'Work from this JD'}
          </button>
          <SlowNote show={copy.isPending} />
        </div>
      </Card>

      <Card className="p-6">
        <div data-testid="shared-jd">
        {jd.department ? (
          <div className="text-base text-base-content/70">
            {jd.department}
            {jd.departmentCode ? ` (${jd.departmentCode})` : ''}
          </div>
        ) : null}
        {jd.summary ? <p className="mt-2 text-base leading-relaxed">{jd.summary}</p> : null}

        <div className="mt-6">
          <Eyebrow>Key responsibilities</Eyebrow>
        </div>
        {jd.responsibilities.map((r, i) => (
          // A JD can repeat a function name or a duty, so its place identifies it.
          <div className="mt-4" key={i}>
            <div className="text-base font-semibold">
              <span className="tnum text-primary">{r.pct}% </span>
              {r.functionName}
            </div>
            <ul className="mt-1 list-disc space-y-1 pl-5 text-base">
              {r.duties.map((d, j) => (
                <li key={j}>{d}</li>
              ))}
            </ul>
          </div>
        ))}

        {jd.sections.map((s) => (
          <div className="mt-6" key={s.label}>
            <Eyebrow>{s.label}</Eyebrow>
            <ul className="mt-2 list-disc space-y-1 pl-5 text-base">
              {s.items.map((item, j) => (
                <li key={j}>{item}</li>
              ))}
            </ul>
          </div>
        ))}
        </div>
      </Card>
    </>
  );
}
