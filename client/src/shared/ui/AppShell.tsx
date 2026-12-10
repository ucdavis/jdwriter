import { Link } from '@tanstack/react-router';
import { appUrl, asset } from '@/lib/basePath.ts';
import { AppFooter } from './AppFooter.tsx';
import { OpenCount } from './OpenCount.tsx';
import { openReportsQueryOptions } from '@/queries/reports.ts';
import { useQuery } from '@tanstack/react-query';
import { useUser } from '@/shared/auth/UserContext.tsx';
import type { ReactNode } from 'react';

import { ADMIN_ROLE } from '@/queries/user.ts';

export { ADMIN_ROLE };

export const useIsAdmin = () => {
  const user = useUser();
  return user.roles.includes(ADMIN_ROLE);
};

/**
 * The app frame: a sticky brand bar over a centred content column.
 *
 * The bar is `ucd-blue` with a `ucd-gold` mark, which is the POC's navy/gold rendered
 * through gunrock rather than through hand-written hex.
 */
export const AppShell = ({ children }: { children: ReactNode }) => {
  const isAdmin = useIsAdmin();

  return (
    // A full-height column, so the footer sits at the bottom of short pages instead of mid-screen.
    <div className="flex min-h-screen flex-col">
      {/* The first stop for a keyboard: past the header to the page itself (WCAG 2.4.1). */}
      <a
        className="sr-only z-[60] rounded-md bg-base-100 px-4 py-2 font-semibold text-primary focus:not-sr-only focus:absolute focus:left-4 focus:top-3"
        href="#main"
      >
        Skip to main content
      </a>
      {/* Wraps onto two rows rather than overlapping on a phone (WCAG 1.4.10). */}
      <header className="sticky top-0 z-50 flex min-h-[60px] flex-wrap items-center justify-between gap-x-6 gap-y-2 bg-ucd-blue px-4 py-2.5 sm:px-8">
        <Link className="flex items-center gap-2.5" to="/">
          <img
            alt=""
            className="h-10 w-10 rounded-md bg-white object-cover"
            src={asset('icon-192.png')}
          />
          <div className="flex flex-col leading-none">
            <span className="text-base font-bold leading-tight text-ucd-gold">
              JDWriter
            </span>
            <span className="hidden text-sm font-semibold tracking-wide text-white/70 sm:inline">
              UC Davis Job Description Studio
            </span>
          </div>
        </Link>
        <nav aria-label="Main" className="flex flex-wrap items-center gap-x-4 gap-y-1">
          <Link
            activeOptions={{ exact: true }}
            className="whitespace-nowrap text-base font-semibold text-white/75 hover:text-ucd-gold"
            to="/"
          >
            Home
          </Link>
          <Link
            className="whitespace-nowrap text-base font-semibold text-white/75 hover:text-ucd-gold"
            to="/classify"
          >
            Classify
          </Link>
          <Link
            className="whitespace-nowrap text-base font-semibold text-white/75 hover:text-ucd-gold"
            to="/departments"
          >
            Department JDs
          </Link>
          <Link
            className="whitespace-nowrap text-base font-semibold text-white/75 hover:text-ucd-gold"
            to="/jds"
          >
            My JDs
          </Link>
          <Link
            className="whitespace-nowrap text-base font-semibold text-white/75 hover:text-ucd-gold"
            to="/vrf"
          >
            Vacancy request
          </Link>
          {isAdmin ? (
            <Link
              className="whitespace-nowrap text-base font-semibold text-white/75 hover:text-ucd-gold"
              to="/backend"
            >
              Back end
              <OpenReports />
            </Link>
          ) : null}
          <a
            className="whitespace-nowrap text-base font-semibold text-white/75 hover:text-ucd-gold"
            href={appUrl('/logout')}
          >
            Sign out
          </a>
        </nav>
      </header>
      <main className="mx-auto w-full max-w-[1100px] flex-1 px-4 py-8 focus:outline-none sm:px-8" id="main" tabIndex={-1}>
        {children}
      </main>
      <AppFooter />
    </div>
  );
};

/**
 * Wraps a curation surface. The server returns 403 regardless; this exists so an
 * author who follows a stale link gets an explanation instead of a failed request.
 */
export const AdminOnly = ({ children }: { children: ReactNode }) => {
  const isAdmin = useIsAdmin();

  if (!isAdmin) {
    return (
      <div className="rounded-xl border border-base-300 bg-base-100 p-6">
        <h2 className="text-xl font-bold">Admin access required</h2>
        <p className="mt-2 text-base text-base-content/70">
          This is the JDWriter back end — envelopes, reclassification review,
          ingest and settings. It is open to JDWriter admins only; ask an admin
          if you need access.
        </p>
        <Link className="btn btn-primary btn-sm mt-4" to="/">
          Back to start
        </Link>
      </div>
    );
  }

  return <>{children}</>;
};

/** Open problem reports, on the admin's Back end link, so a new one is noticed from any page. */
const OpenReports = () => {
  const open = useQuery(openReportsQueryOptions()).data?.open ?? 0;
  return <OpenCount open={open} />;
};
