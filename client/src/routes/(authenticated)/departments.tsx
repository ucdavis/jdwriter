import { Card, PageHeader } from '@/shared/ui/primitives.tsx';
import { usePageTitle } from '@/shared/ui/usePageTitle.ts';
import { departmentTemplatesQueryOptions } from '@/queries/classes.ts';
import type { DepartmentTemplatesResponse } from '@/lib/contracts.ts';
import type { RouterContext } from '@/main.tsx';
import { useSuspenseQuery } from '@tanstack/react-query';
import { createFileRoute, Link } from '@tanstack/react-router';
import { useState } from 'react';

export const Route = createFileRoute('/(authenticated)/departments')({
  component: DepartmentsPage,
  loader: ({ context }: { context: RouterContext }) => context.queryClient.ensureQueryData(departmentTemplatesQueryOptions()),
});

type Template = DepartmentTemplatesResponse['units'][number]['templates'][number];

const matches = (t: Template, unit: string, q: string) =>
  q === '' || [unit, t.department, t.classTitle, t.ucJobCode].join('\n').toLowerCase().includes(q);

/**
 * Department JDs (decided 2026-12-10): a class's template built only from one department's JDs, so
 * what that department always requires — a specialty's licenses, say — is already in it. Grouped by
 * unit, Med first: departments there differ most. Each opens the build at /class/{slug}?dept={id}.
 */
function DepartmentsPage() {
  usePageTitle('Department JDs');
  const { data } = useSuspenseQuery(departmentTemplatesQueryOptions());
  const [query, setQuery] = useState('');
  const q = query.trim().toLowerCase();

  const units = data.units
    .map((u) => ({ ...u, templates: u.templates.filter((t) => matches(t, `${u.unit} ${u.unitName}`, q)) }))
    .filter((u) => u.templates.length > 0);
  const shown = units.reduce((n, u) => n + u.templates.length, 0);

  return (
    <>
      <PageHeader
        sub="A department's own version of a class's template, built only from that department's job descriptions — so the licenses and duties it always has are already there. Pick your unit and department, then the class."
        title="Department JDs"
      />

      {data.units.length === 0 ? (
        <Card className="p-6">
          <p className="text-base" data-testid="departments-empty">
            There are no department templates yet. An admin creates one once a department has more than three job
            descriptions in a class. Until then, start from the class&apos;s own template.
          </p>
        </Card>
      ) : (
        <>
          <input
            aria-label="Search department templates"
            className="input input-bordered mb-2 w-full max-w-xl"
            onChange={(e) => setQuery(e.target.value)}
            placeholder="Search by unit, department or class"
            type="search"
            value={query}
          />
          <p className="sr-only" role="status">
            {q ? `${shown} department template${shown === 1 ? '' : 's'} match.` : ''}
          </p>

          {units.length === 0 ? <p className="mt-4 text-base text-base-content/70">No match.</p> : null}

          {units.map((u) => (
            <section aria-labelledby={`unit-${u.businessUnit || 'none'}`} className="mt-6" key={u.businessUnit}>
              <h2 className="text-2xl font-bold" id={`unit-${u.businessUnit || 'none'}`}>
                {u.unit ? `${u.unit} — ${u.unitName}` : u.unitName}
              </h2>
              <Card className="mt-3 p-0">
                <ul className="divide-y divide-base-300" data-testid={`unit-${u.unit || 'none'}`}>
                  {byDepartment(u.templates).map(([department, templates]) => (
                    <li className="px-5 py-4" key={department}>
                      <div className="text-lg font-semibold">{department}</div>
                      <ul className="mt-1 space-y-1">
                        {templates.map((t) => (
                          <li className="text-base" key={t.id}>
                            <Link
                              className="font-semibold text-primary hover:underline"
                              params={{ slug: t.slug }}
                              search={{ dept: t.id }}
                              to="/class/$slug"
                            >
                              {t.classTitle}
                            </Link>{' '}
                            <span className="text-base-content/70">
                              · <span className="tnum">{t.ucJobCode}</span> · built from {t.jdCount} job descriptions
                            </span>
                          </li>
                        ))}
                      </ul>
                    </li>
                  ))}
                </ul>
              </Card>
            </section>
          ))}
        </>
      )}
    </>
  );
}

/** A unit's templates under each department, in the order the server sends them (by department, then class). */
const byDepartment = (templates: Template[]): Array<[string, Template[]]> => {
  const groups = new Map<string, Template[]>();
  for (const t of templates) {
    groups.set(t.department, [...(groups.get(t.department) ?? []), t]);
  }
  return [...groups.entries()];
};
