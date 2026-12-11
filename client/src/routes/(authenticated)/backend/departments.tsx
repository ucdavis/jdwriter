import { messageOf } from '@/features/browse/NlIntake.tsx';
import type { DepartmentGroup } from '@/lib/contracts.ts';
import type { RouterContext } from '@/main.tsx';
import { departmentGroupsQueryOptions, useBuildDepartmentTemplate, useRemoveDepartmentTemplate } from '@/queries/admin.ts';
import { isAdmin } from '@/queries/user.ts';
import { AdminOnly } from '@/shared/ui/AppShell.tsx';
import { Badge, Card, Note, PageHeader, SlowNote } from '@/shared/ui/primitives.tsx';
import { usePageTitle } from '@/shared/ui/usePageTitle.ts';
import { useQuery } from '@tanstack/react-query';
import { createFileRoute, Link } from '@tanstack/react-router';
import { useState } from 'react';

export const Route = createFileRoute('/(authenticated)/backend/departments')({
  component: DepartmentTemplatesPage,
  loader: async ({ context }: { context: RouterContext }) => {
    if (await isAdmin(context.queryClient)) {
      await context.queryClient.ensureQueryData(departmentGroupsQueryOptions());
    }
  },
});

function DepartmentTemplatesPage() {
  usePageTitle('Department templates · Back end');
  return (
    <AdminOnly>
      <DepartmentTemplatesContent />
    </AdminOnly>
  );
}

const keyOf = (g: DepartmentGroup) => `${g.classProfileId}|${g.businessUnit}|${g.department}`;

/** A unit's groups under each department, in the server's order (department, then class). */
const byDepartment = (groups: DepartmentGroup[]): Array<[string, DepartmentGroup[]]> => {
  const departments = new Map<string, DepartmentGroup[]>();
  for (const g of groups) {
    departments.set(g.department, [...(departments.get(g.department) ?? []), g]);
  }
  return [...departments.entries()];
};

/** Most of a department's JDs in a class require a license the class's template doesn't list. */
const sharesLicense = (g: DepartmentGroup) => g.commonLicenses.length > 0;

/**
 * Department templates (decided 2026-12-10): every group of a class's JDs from one department of one
 * unit with more than three JDs, and each template built. A template is built on request — several
 * model calls — and rebuilt when more of the department's JDs come in.
 *
 * Each department is one line until opened, so a unit with hundreds of groups fits on a page. A
 * department where most JDs share a license the class's template lacks is flagged: that is the
 * case a template is for.
 */
function DepartmentTemplatesContent() {
  const { data, error } = useQuery(departmentGroupsQueryOptions());
  const build = useBuildDepartmentTemplate();
  const remove = useRemoveDepartmentTemplate();
  const [working, setWorking] = useState<string | null>(null);
  const [onlyLicenses, setOnlyLicenses] = useState(false);

  if (!data) {
    return error ? <Note tone="red">{messageOf(error)}</Note> : null;
  }

  const shown = onlyLicenses ? data.groups.filter(sharesLicense) : data.groups;
  const units = [...new Set(shown.map((g) => g.businessUnit))];
  const failed = build.error ?? remove.error;

  const row = (g: DepartmentGroup) => {
    const key = keyOf(g);
    const busy = working === key && (build.isPending || remove.isPending);
    const grown = g.templateId != null && g.jdCount > (g.templateJdCount ?? 0);
    return (
      <tr key={key}>
        <td>
          <Link className="text-primary hover:underline" params={{ slug: g.slug }} to="/class/$slug">
            {g.classTitle}
          </Link>{' '}
          <span className="tnum text-base-content/70">{g.ucJobCode}</span>
        </td>
        <td className="text-right tnum">{g.jdCount}</td>
        <td>
          {sharesLicense(g) ? (
            <ul className="list-disc pl-4 text-error">
              {g.commonLicenses.map((l) => (
                <li key={l}>{l}</li>
              ))}
            </ul>
          ) : (
            <span className="text-base-content/60">None found</span>
          )}
        </td>
        <td>
          <div className="flex flex-wrap items-center gap-2">
            {g.templateId != null ? (
              <>
                <Badge tone="green">Built from {g.templateJdCount}</Badge>
                {grown ? <Badge tone="yellow">{g.jdCount - (g.templateJdCount ?? 0)} new</Badge> : null}
                <Link
                  className="text-primary hover:underline"
                  params={{ slug: g.slug }}
                  search={{ dept: g.templateId }}
                  to="/class/$slug"
                >
                  Open
                </Link>
              </>
            ) : null}
            {g.qualifies ? (
              <button
                className={`btn btn-sm ${g.templateId == null ? 'btn-primary' : ''}`}
                disabled={build.isPending || remove.isPending}
                onClick={() => {
                  setWorking(key);
                  build.mutate({ businessUnit: g.businessUnit, classProfileId: g.classProfileId, department: g.department });
                }}
                type="button"
              >
                {busy && build.isPending ? 'Building…' : g.templateId == null ? 'Create' : 'Rebuild'}
              </button>
            ) : (
              <span className="text-sm text-base-content/70">Fewer than {data.minJds} JDs now</span>
            )}
            {g.templateId != null ? (
              <button
                className="btn btn-ghost btn-sm text-error"
                disabled={build.isPending || remove.isPending}
                onClick={() => {
                  if (window.confirm(`Remove the ${g.label} template for ${g.classTitle}? JDs written from it keep their text.`)) {
                    setWorking(key);
                    remove.mutate(g.templateId!);
                  }
                }}
                type="button"
              >
                Remove
              </button>
            ) : null}
            <SlowNote show={busy && build.isPending} />
          </div>
        </td>
      </tr>
    );
  };

  return (
    <>
      <PageHeader
        eyebrow="Back end · Department templates"
        sub={`A department's own version of a class's template, built only from its JDs, for departments that need what the class's template doesn't have — usually licenses. A department qualifies with ${data.minJds} or more JDs in a class. Authors see a class's templates on its page.`}
        title="Department templates"
      />

      {failed ? (
        <div className="mb-4" role="alert">
          <Note tone="red">{messageOf(failed)}</Note>
        </div>
      ) : null}

      {data.groups.length === 0 ? (
        <Card className="p-6">
          <p className="text-base" data-testid="department-groups-empty">
            No department has {data.minJds} or more job descriptions in one class yet.
          </p>
        </Card>
      ) : (
        <label className="mb-4 flex cursor-pointer items-center gap-2 text-base font-semibold">
          <input
            checked={onlyLicenses}
            className="toggle toggle-error toggle-sm"
            onChange={() => setOnlyLicenses((v) => !v)}
            type="checkbox"
          />
          Only departments with a shared license
        </label>
      )}

      {units.map((unit) => {
        const groups = shown.filter((g) => g.businessUnit === unit);
        const first = groups[0];
        return (
          <section className="mb-8" key={unit}>
            <h2 className="text-2xl font-bold">{first.unit ? `${first.unit} — ${first.unitName}` : first.unitName}</h2>
            <Card className="mt-3 p-0">
              <div className="divide-y divide-base-300" data-testid={`groups-${first.unit || 'none'}`}>
                {byDepartment(groups).map(([department, rows]) => {
                  const licensed = rows.filter(sharesLicense).length;
                  const built = rows.filter((g) => g.templateId != null).length;
                  const jds = rows.reduce((n, g) => n + g.jdCount, 0);
                  return (
                    <details data-testid="department" key={department}>
                      <summary className="flex cursor-pointer flex-wrap items-center gap-x-3 gap-y-1 px-5 py-3 hover:bg-base-200">
                        <span className="text-base font-semibold">{department}</span>
                        <span className="text-sm text-base-content/70">
                          {rows.length} class{rows.length === 1 ? '' : 'es'} · <span className="tnum">{jds}</span> JDs
                        </span>
                        {licensed > 0 ? (
                          <Badge tone="red">
                            Shared license{licensed > 1 ? ` in ${licensed} classes` : ''}
                          </Badge>
                        ) : null}
                        {built > 0 ? <Badge tone="green">{built} built</Badge> : null}
                      </summary>
                      <div className="overflow-x-auto px-2 pb-3">
                        <table className="table table-sm">
                          <thead>
                            <tr>
                              <th>Class</th>
                              <th className="text-right">JDs</th>
                              <th>Licenses most require, not in the class&apos;s template</th>
                              <th>Template</th>
                            </tr>
                          </thead>
                          <tbody>{rows.map(row)}</tbody>
                        </table>
                      </div>
                    </details>
                  );
                })}
              </div>
            </Card>
          </section>
        );
      })}
    </>
  );
}
