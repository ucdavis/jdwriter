import { Badge, NoPersonalInfo, SlowNote, type Tone } from '@/shared/ui/primitives.tsx';
import type { ArchivedJd } from '@/lib/contracts.ts';
import { messageOf } from '@/features/browse/NlIntake.tsx';
import { useArchive, useStartFromArchive } from '@/queries/classes.ts';
import { useNavigate } from '@tanstack/react-router';
import { useDialog } from '@/shared/ui/useDialog.ts';
import { CopyLink } from '@/shared/ui/CopyLink.tsx';
import { useEffect, useRef, useState } from 'react';

const originLabel: Record<ArchivedJd['origin'], string> = {
  authored: 'Written in JDWriter',
  classify: 'From Classify',
  export: 'HRTMS',
  imported: 'Imported',
};

/**
 * The envelope's "Built from N job descriptions" badge, which opens the class's own JDs to search,
 * preview and work from (asked 2026-12-10: the badge replaces a separate "start from an archived
 * job description" line). Working from one is the goodness-of-fit rewrite that keeps a unit's
 * specifics — its duties placed under the class's functions, its summary kept — saved as a draft
 * that opens here, to be checked like any other build. A class with no archived JDs shows the badge
 * as plain text.
 *
 * Each JD can be shared by link (decided 2026-12-10): /class/{slug}?jd={id} opens this list on that
 * JD's preview (`openJd`), ready to work from. `onClose` lets the page drop the link's ?jd.
 */
export const ArchivePicker = ({
  label,
  onClose,
  openJd,
  slug,
  tone,
}: {
  label: string;
  onClose?: () => void;
  openJd?: number;
  slug: string;
  tone: Tone;
}) => {
  const archive = useArchive(slug);
  const [open, setOpen] = useState(openJd != null);
  const jds = archive.data?.jds ?? [];

  if (jds.length === 0) {
    return <Badge tone={tone}>{label}</Badge>;
  }

  return (
    <>
      <button
        className="cursor-pointer rounded-full hover:underline hover:opacity-85"
        onClick={() => setOpen(true)}
        title="See them, and work from one"
        type="button"
      >
        <Badge tone={tone}>{label}</Badge>
        <span className="sr-only">: see them, and work from one</span>
      </button>
      {open ? (
        <ArchiveDialog
          initialJd={openJd}
          jds={jds}
          onClose={() => {
            setOpen(false);
            onClose?.();
          }}
          slug={slug}
        />
      ) : null}
    </>
  );
};

const matches = (jd: ArchivedJd, query: string) => {
  const q = query.trim().toLowerCase();
  return (
    q === '' ||
    [jd.workingTitle, jd.department, jd.summary, ...jd.responsibilities.flatMap((r) => [r.functionName, ...r.duties])]
      .join('\n')
      .toLowerCase()
      .includes(q)
  );
};

const ArchiveDialog = ({
  initialJd,
  jds,
  onClose,
  slug,
}: {
  initialJd?: number;
  jds: ArchivedJd[];
  onClose: () => void;
  slug: string;
}) => {
  const [query, setQuery] = useState('');
  const [chosen, setChosen] = useState<ArchivedJd | null>(() => jds.find((jd) => jd.id === initialJd) ?? null);
  const start = useStartFromArchive(slug);
  const navigate = useNavigate();
  const shown = jds.filter((jd) => matches(jd, query));
  const box = useDialog<HTMLDivElement>(onClose);
  const heading = useRef<HTMLHeadingElement>(null);

  const shownView = useRef(chosen);

  // Moving between the list and a preview replaces what had focus; it goes to the new view's title.
  useEffect(() => {
    if (shownView.current !== chosen) {
      shownView.current = chosen;
      heading.current?.focus();
    }
  }, [chosen]);

  const workFrom = (jd: ArchivedJd) =>
    start.mutate(jd.id, {
      onSuccess: (r) => {
        onClose();
        void navigate({ params: { slug: r.slug }, search: { draft: r.authoredJdId }, to: '/class/$slug' });
      },
    });

  return (
    <div aria-labelledby="archive-dialog-title" aria-modal className="modal modal-open" role="dialog">
      <div className="modal-box max-w-3xl" ref={box}>
        {chosen ? (
          <>
            <button className="text-base text-primary hover:underline" onClick={() => setChosen(null)} type="button">
              ← All archived job descriptions
            </button>
            <h2 className="mt-2 text-2xl font-bold focus:outline-none" id="archive-dialog-title" ref={heading} tabIndex={-1}>
              {chosen.workingTitle}
            </h2>
            <div className="mt-1 flex flex-wrap items-center gap-2 text-base text-base-content/70">
              {chosen.department}
              <Badge tone="muted">{originLabel[chosen.origin]}</Badge>
              <CopyLink
                className="btn btn-ghost btn-xs"
                key={chosen.id}
                label="Copy link to share"
                path={`/class/${encodeURIComponent(slug)}?jd=${chosen.id}`}
              />
            </div>
            <div className="mt-4 max-h-[50vh] overflow-y-auto pr-1" data-testid="archive-preview">
              {chosen.summary ? <p className="text-base leading-relaxed">{chosen.summary}</p> : null}
              {chosen.responsibilities.map((r, i) => (
                // Archived JDs can repeat a function name or a duty, so its place identifies it.
                <div className="mt-4" key={i}>
                  <div className="text-base font-semibold">
                    {r.pct != null ? <span className="tnum text-primary">{r.pct}% </span> : null}
                    {r.functionName}
                  </div>
                  <ul className="mt-1 list-disc space-y-1 pl-5 text-base">
                    {r.duties.map((d, j) => (
                      <li key={j}>{d}</li>
                    ))}
                  </ul>
                </div>
              ))}
            </div>
            {chosen.responsibilities.some((r) => r.duties.length === 0) ? (
              <p className="mt-4 text-sm text-base-content/80" data-testid="titles-only">
                {chosen.responsibilities.every((r) => r.duties.length === 0) ? 'Lists its' : 'Lists some'} responsibilities
                by title only. Working from it fills in this class&apos;s duties under each, for you to edit.
              </p>
            ) : null}
            <p className="mt-4 text-sm text-base-content/70">
              Its summary and duties come into the builder under this class&apos;s responsibilities, replacing
              anything you&apos;ve changed so far. The class&apos;s qualifications stay, and work outside the
              class is left out. You&apos;ll check it before moving on, as usual.
            </p>
            <div className="mt-2">
              <NoPersonalInfo lead="Working from it sends this JD to the AI." removed="when-added" />
            </div>
            {start.error ? (
              <p className="mt-2 text-sm text-error" role="alert">
                {messageOf(start.error)}
              </p>
            ) : null}
            <div className="modal-action">
              <button className="btn btn-ghost" onClick={onClose} type="button">
                Close
              </button>
              <button className="btn btn-primary" disabled={start.isPending} onClick={() => workFrom(chosen)} type="button">
                {start.isPending ? 'Placing its duties…' : 'Work from this JD'}
              </button>
              <SlowNote show={start.isPending} />
            </div>
          </>
        ) : (
          <>
            <div className="flex items-start justify-between gap-3">
              <h2 className="text-2xl font-bold focus:outline-none" id="archive-dialog-title" ref={heading} tabIndex={-1}>
                Archived job descriptions
              </h2>
              <button className="btn btn-ghost btn-sm" onClick={onClose} type="button">
                Close
              </button>
            </div>
            <input
              aria-label="Search archived job descriptions"
              className="input input-bordered mt-3 w-full"
              data-autofocus
              onChange={(e) => setQuery(e.target.value)}
              placeholder="Search by title, department or wording"
              type="search"
              value={query}
            />
            <p className="sr-only" role="status">
              {query.trim() ? `${shown.length} job description${shown.length === 1 ? '' : 's'} match.` : ''}
            </p>
            <ul className="mt-3 max-h-[55vh] divide-y divide-base-300 overflow-y-auto" data-testid="archive-list">
              {shown.map((jd) => (
                <li key={jd.id}>
                  <button
                    className="w-full px-1 py-2.5 text-left hover:bg-base-200"
                    onClick={() => {
                      start.reset();
                      setChosen(jd);
                    }}
                    type="button"
                  >
                    <div className="text-base font-semibold">{jd.workingTitle}</div>
                    <div className="mt-0.5 flex flex-wrap items-center gap-2 text-sm text-base-content/70">
                      {jd.department}
                      <Badge tone="muted">{originLabel[jd.origin]}</Badge>
                      <span>
                        {jd.responsibilities.length} responsibilit{jd.responsibilities.length === 1 ? 'y' : 'ies'}
                      </span>
                    </div>
                  </button>
                </li>
              ))}
              {shown.length === 0 ? <li className="py-3 text-base text-base-content/70">No match.</li> : null}
            </ul>
          </>
        )}
      </div>
      <button aria-label="Close dialog" className="modal-backdrop" onClick={onClose} tabIndex={-1} type="button" />
    </div>
  );
};
