import { Card, Eyebrow, PageHeader } from '@/shared/ui/primitives.tsx';
import { usePageTitle } from '@/shared/ui/usePageTitle.ts';
import { FinalJd } from '@/features/build/FinalJd.tsx';
import { savedJdQueryOptions, useDeleteJd, useShareJd } from '@/queries/jds.ts';
import { CopyLink } from '@/shared/ui/CopyLink.tsx';
import { messageOf } from '@/features/browse/NlIntake.tsx';
import type { SavedJd } from '@/lib/contracts.ts';
import { createFileRoute, Link, useNavigate } from '@tanstack/react-router';
import { useSuspenseQuery } from '@tanstack/react-query';
import type { RouterContext } from '@/main.tsx';

export const Route = createFileRoute('/(authenticated)/jds/$id')({
  component: SavedJdPage,
  loader: ({ context, params }: { context: RouterContext; params: { id: string } }) =>
    context.queryClient.ensureQueryData(savedJdQueryOptions(Number(params.id))),
});

function SavedJdPage() {
  const { id } = Route.useParams();
  const { data: jd } = useSuspenseQuery(savedJdQueryOptions(Number(id)));
  const remove = useDeleteJd();
  const navigate = useNavigate();
  const name = jd.workingTitle || jd.title;
  usePageTitle(`${name} · My JDs`);

  return (
    <>
      <PageHeader
        back={{ label: 'Back to saved JDs', to: '/jds' }}
        eyebrow={`Saved ${new Date(jd.updatedAt).toLocaleString()}${jd.createdBy ? ` · ${jd.createdBy}` : ''}`}
        title={name}
      />

      {jd.assembled ? null : (
        <p className="mb-3 text-base text-warning-ink" data-testid="not-assembled">
          Draft — saved before it was assembled. Continue editing to finish it.
        </p>
      )}

      <div className="mb-4 flex justify-end gap-2">
        {jd.draftState ? (
          <Link
            className="btn btn-primary btn-sm"
            params={{ slug: jd.slug }}
            search={{ draft: jd.authoredJdId ?? Number(id) }}
            to="/class/$slug"
          >
            Continue editing
          </Link>
        ) : null}
        <button
          className="btn btn-ghost btn-sm text-error"
          disabled={remove.isPending}
          onClick={() => {
            if (window.confirm(`Delete “${name}”? This can’t be undone.`)) {
              remove.mutate(Number(id), { onSuccess: () => void navigate({ to: '/jds' }) });
            }
          }}
          type="button"
        >
          Delete this JD
        </button>
      </div>

      {jd.canShare ? <ShareCard id={Number(id)} shareKey={jd.shareKey} /> : null}

      {jd.authorAdditions.length > 0 || jd.notes ? (
        <Card className="mb-5 p-5">
          {jd.authorAdditions.length > 0 ? (
            <>
              <Eyebrow>Added beyond the envelope</Eyebrow>
              <ul className="mt-2 list-disc space-y-1 pl-5 text-base">
                {jd.authorAdditions.map((a) => (
                  <li key={a}>{a}</li>
                ))}
              </ul>
            </>
          ) : null}
          {jd.notes ? (
            <div className={jd.authorAdditions.length > 0 ? 'mt-4' : ''}>
              <Eyebrow>Notes to HR</Eyebrow>
              <p className="mt-1 text-base">{jd.notes}</p>
            </div>
          ) : null}
        </Card>
      ) : null}

      <FinalJd result={jd} />
    </>
  );
}

/**
 * Share a finished JD by link, so a colleague can write from it (decided 2026-12-10). They see its
 * text, never these notes to HR, and working from it gives them their own copy.
 */
const ShareCard = ({ id, shareKey }: { id: number; shareKey: SavedJd['shareKey'] }) => {
  const share = useShareJd(id);

  return (
    <Card className="mb-5 p-5">
      <h2 className="eyebrow" data-testid="share-jd">
        Share
      </h2>
      {shareKey ? (
        <>
          <p className="mt-1 text-base">
            Shared by link. Anyone with access to JDWriter who has the link can read this JD and start their own
            from it. They don&apos;t see your notes to HR, and your JD stays as it is.
          </p>
          <div className="mt-3 flex flex-wrap items-center gap-2">
            <CopyLink className="btn btn-primary btn-sm" path={`/shared/${shareKey}`} />
            <button
              className="btn btn-ghost btn-sm"
              disabled={share.isPending}
              onClick={() => share.mutate(false)}
              type="button"
            >
              Stop sharing
            </button>
          </div>
        </>
      ) : (
        <>
          <p className="mt-1 text-base">
            Share a link so a colleague can write their own JD from this one. You can stop sharing at any time.
          </p>
          <button
            className="btn btn-sm mt-3"
            disabled={share.isPending}
            onClick={() => share.mutate(true)}
            type="button"
          >
            Share by link
          </button>
        </>
      )}
      {share.error ? (
        <p className="mt-2 text-sm text-error" role="alert">
          {messageOf(share.error)}
        </p>
      ) : null}
    </Card>
  );
};
