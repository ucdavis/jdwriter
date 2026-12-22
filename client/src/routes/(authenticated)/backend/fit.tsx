import { AdminOnly } from '@/shared/ui/AppShell.tsx';
import { usePageTitle } from '@/shared/ui/usePageTitle.ts';
import { isAdmin } from '@/queries/user.ts';
import { Badge, Card, Eyebrow, NoPersonalInfo, Note, PageHeader } from '@/shared/ui/primitives.tsx';
import { createFileRoute, Link } from '@tanstack/react-router';
import { messageOf } from '@/features/browse/NlIntake.tsx';
import { misfitsQueryOptions, useMisfits } from '@/queries/classes.ts';
import { useRewriteToFit, useSuggestClass } from '@/queries/authoring.ts';
import type { FitRewriteResponse, Misfit } from '@/lib/contracts.ts';
import type { RouterContext } from '@/main.tsx';

const CAP = 150;

export const Route = createFileRoute('/(authenticated)/backend/fit')({
  component: FitPage,
  loader: async ({ context }: { context: RouterContext }) => {
    if (await isAdmin(context.queryClient)) {
      await context.queryClient.ensureQueryData(misfitsQueryOptions(90));
    }
  },
});

/**
 * The reverse comparison: which real JDs fit their assigned class poorly?
 *
 * These are reclassification candidates. So is a JD that supervises in a class that can't —
 * not a supervisor or manager class, or union-represented — however well its duties fit
 * (decided 2026-12-22); those come first. Low coverage is not automatically a wrong
 * class — genuinely idiosyncratic work looks the same from here — which is why each row
 * offers a suggestion rather than a verdict. A JD that has been dealt with — rewritten to fit, or
 * marked on its own page as belonging — shows as reviewed instead, below the ones still to do.
 */
function FitPage() {
  usePageTitle('Reclassification · Admin');
  return (
    <AdminOnly>
      <FitContent />
    </AdminOnly>
  );
}

// Inside the gate so the admin-only query never fires for an Author.
function FitContent() {
  const { data } = useMisfits(90);
  const misfits = data?.misfits ?? [];
  const open = misfits.filter((m) => !m.reviewed);
  const reviewed = misfits.filter((m) => m.reviewed);
  // Still to do first, worst fit first; the reviewed after them.
  const shown = [...open, ...reviewed].slice(0, CAP);
  const totalJds = data?.totalJds ?? 0;
  const threshold = data?.threshold ?? 90;
  const lowFit = misfits.filter((m) => m.coveredPct !== null && m.coveredPct < threshold).length;
  const supervising = misfits.filter((m) => m.supervisionProblem).length;

  return (
    <>
      <PageHeader
        eyebrow="Admin · goodness of fit"
        sub={`JDs whose responsibilities fall below ${threshold}% coverage of their assigned class standard, and JDs that supervise in a class that can't. These are the positions most likely mis-slotted — check which class actually fits.`}
        title="Reclassification"
      />
      <div className="-mt-4 mb-5">
        <NoPersonalInfo lead="Suggesting a class and rewriting to fit send the JD to the AI." removed="when-added" />
      </div>

      <div className="space-y-4">
        <Card className="p-5">
          <Eyebrow>Summary</Eyebrow>
          <div className="mt-2 flex items-baseline gap-3">
            <span className="text-3xl font-bold tnum">{lowFit}</span>
            <span className="text-base text-base-content/70">
              of {totalJds} JDs fit their assigned class below {threshold}% ·{' '}
              {Math.round((1 - lowFit / (totalJds || 1)) * 100)}% fit well
            </span>
          </div>
          {supervising > 0 ? (
            <p className="mt-1 text-base text-base-content/70" data-testid="fit-supervising">
              {supervising} JD{supervising === 1 ? '' : 's'} supervise
              {supervising === 1 ? 's' : ''} in a class that can&apos;t supervise
            </p>
          ) : null}
          <p className="mt-1 text-base text-base-content/70" data-testid="fit-progress">
            {open.length} to review · {reviewed.length} reviewed
          </p>
          {misfits.length > CAP ? (
            <p className="mt-1 text-sm text-base-content/70">
              Showing the first {CAP}.
            </p>
          ) : null}
        </Card>

        <div className="space-y-2">
          {shown.map((m) => (
            <MisfitRow key={`${m.slug}-${m.sourceFile}`} misfit={m} />
          ))}
          {misfits.length === 0 ? (
            <Card className="p-6">
              <p className="text-base text-base-content/70">
                Every JD fits its class at ≥{threshold}%, and none supervises in a class that
                can&apos;t. No reclassification candidates.
              </p>
            </Card>
          ) : null}
        </div>
      </div>
    </>
  );
}

const MisfitRow = ({ misfit }: { misfit: Misfit }) => {
  const suggest = useSuggestClass();
  const rewrite = useRewriteToFit();

  const matches = suggest.data?.matches;
  const best = matches?.[0];
  const bestIsCurrent = best?.slug === misfit.slug;

  const pct = misfit.coveredPct;
  const tone = pct === null ? 'muted' : pct >= 90 ? 'green' : pct >= 80 ? 'yellow' : pct >= 60 ? 'orange' : 'red';

  return (
    <Card className="p-4">
      <div className="flex items-start justify-between gap-3">
        <div className="min-w-0 flex-1">
          <div className="flex items-center gap-2">
            {misfit.supervisionProblem ? <Badge tone="red">Supervises</Badge> : null}
            <Badge tone={tone}>{pct === null ? 'Fit not measured' : `${pct}% fit`}</Badge>

            <Link
              className="truncate text-base font-semibold text-primary hover:underline"
              params={{ _splat: misfit.sourceFile, slug: misfit.slug }}
              to="/backend/jd/$slug/$"
            >
              {misfit.sourceFile.replace(/\.html$/i, '')}
            </Link>
          </div>
          <div className="mt-1 text-base text-base-content/70">
            Currently: <span className="font-semibold text-base-content">{misfit.classTitle}</span>{' '}
            (code <span className="tnum">{misfit.ucJobCode}</span>)
          </div>
          {misfit.supervisionProblem ? (
            <div className="mt-1 text-base text-error" data-testid="supervision-problem">
              {misfit.supervisionProblem}
            </div>
          ) : null}
          {misfit.idiosyncratic.length > 0 ? (
            <div className="mt-1 text-sm text-base-content/70">
              Idiosyncratic work:{' '}
              {misfit.idiosyncratic.map((u) => `${u.name} (${u.pct}%)`).join(', ')}
            </div>
          ) : null}
        </div>
        {misfit.reviewed ? (
          <div className="flex shrink-0 flex-col items-end text-right" data-testid="fit-review">
            <Badge tone="green">Reviewed</Badge>
            <span className="mt-1 text-sm text-base-content/70">
              {misfit.reviewed.kind === 'rewritten'
                ? `Rewritten to fit ${misfit.reviewed.rewrittenTo ?? 'a class'}`
                : 'Belongs in this class'}
              {misfit.reviewed.by ? ` · ${misfit.reviewed.by}` : ''} ·{' '}
              {new Date(misfit.reviewed.at).toLocaleDateString()}
            </span>
          </div>
        ) : (
          <div className="flex shrink-0 gap-1.5">
            <button
              className="btn btn-outline btn-sm"
              disabled={suggest.isPending}
              onClick={() =>
                suggest.mutate({ slug: misfit.slug, sourceFile: misfit.sourceFile })
              }
              type="button"
            >
              {suggest.isPending ? 'Matching…' : 'Suggest class'}
            </button>
            <button
              className="btn btn-outline btn-sm"
              disabled={rewrite.isPending}
              onClick={() =>
                rewrite.mutate({ slug: misfit.slug, sourceFile: misfit.sourceFile })
              }
              title={`Draft a new JD for ${misfit.classTitle} from this one`}
              type="button"
            >
              {rewrite.isPending && !rewrite.variables?.targetSlug
                ? 'Rewriting…'
                : 'Rewrite to fit'}
            </button>
          </div>
        )}
      </div>

      {suggest.error ? (
        <div className="mt-2">
          <Note tone="red">{messageOf(suggest.error)}</Note>
        </div>
      ) : null}
      {rewrite.error ? (
        <div className="mt-2">
          <Note tone="red">{messageOf(rewrite.error)}</Note>
        </div>
      ) : null}
      {rewrite.data ? <RewriteResult result={rewrite.data} /> : null}

      {matches ? (
        <div className="mt-3 rounded-lg border border-base-300 bg-base-200 p-3">
          {bestIsCurrent ? (
            <div className="text-base text-base-content/70">
              {misfit.supervisionProblem ? (
                <>
                  By its duties, the best fit is still{' '}
                  <span className="font-semibold text-base-content">{misfit.classTitle}</span> —
                  but that class can&apos;t supervise. Either the position supervises and belongs
                  in a supervisor or manager class, or it leads and its JD should say so.
                </>
              ) : (
                <>
                  Best fit is still{' '}
                  <span className="font-semibold text-base-content">{misfit.classTitle}</span> —
                  the low coverage is genuinely idiosyncratic work, not a wrong class.
                </>
              )}
            </div>
          ) : best ? (
            <div className="text-base">
              Better match:{' '}
              <Link
                className="font-semibold text-primary hover:underline"
                params={{ slug: best.slug }}
                to="/class/$slug"
              >
                {best.title}
              </Link>{' '}
              <Badge tone="green">{best.confidence}%</Badge>
              <button
                className="btn btn-primary btn-sm ml-2"
                disabled={rewrite.isPending}
                onClick={() =>
                  rewrite.mutate({
                    slug: misfit.slug,
                    sourceFile: misfit.sourceFile,
                    targetSlug: best.slug,
                  })
                }
                type="button"
              >
                {rewrite.isPending && rewrite.variables?.targetSlug === best.slug
                  ? 'Rewriting…'
                  : `Rewrite to fit ${best.title}`}
              </button>
              <div className="mt-1 text-base text-base-content/70">{best.rationale}</div>
            </div>
          ) : null}
          {matches.length > 1 ? (
            <div className="mt-2 text-sm text-base-content/70">
              Also:{' '}
              {matches
                .slice(1, 3)
                .map((x) => `${x.title} (${x.confidence}%)`)
                .join(' · ')}
            </div>
          ) : null}
        </div>
      ) : null}
    </Card>
  );
};

/**
 * A rewrite is a draft, not a JD: the analyst opens it in the build screen, where the
 * carried-over duties go through the envelope check and assembly like any other.
 */
const RewriteResult = ({ result }: { result: FitRewriteResponse }) => (
  <div className="mt-3 rounded-lg border border-success/30 bg-success/5 p-3 text-base">
    <div>
      Draft written for <span className="font-semibold">{result.title}</span>: {result.keptFunctions}{' '}
      function{result.keptFunctions === 1 ? '' : 's'} kept, {result.carriedDuties} of the
      incumbent&apos;s duties carried over, {result.matchedDuties} matched to standard duties.{' '}
      <Link
        className="font-semibold text-primary hover:underline"
        params={{ slug: result.slug }}
        search={{ draft: result.authoredJdId }}
        to="/class/$slug"
      >
        Open draft →
      </Link>
    </div>
    {result.outside.length > 0 ? (
      <div className="mt-2 text-base text-base-content/70">
        Left out — outside this class:
        <ul className="mt-1 list-disc pl-5">
          {result.outside.map((o) => (
            <li key={o.text}>
              {o.text}
              {o.pct === null ? '' : ` (${o.pct}%)`} — {o.reason}
            </li>
          ))}
        </ul>
      </div>
    ) : null}
  </div>
);
