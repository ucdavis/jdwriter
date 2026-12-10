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

/**
 * Department templates (decided 2026-12-10): every group of a class's JDs from one department of one
 * unit with more than three JDs, and each template built. A template is built on request — several
 * model calls — and rebuilt when more of the department's JDs come in.
 */
function DepartmentTemplatesContent() {
  const { data, error } = useQuery(departmentGroupsQueryOptions());
  const build = useBuildDepartmentTemplate();
  const remove = useRemoveDepartmentTemplate();
  const [working, setWorking] = useState<string | null>(null);

  if (!data) {
    return error ? <Note tone="red">{messageOf(error)}</Note> : null;
  }

  const units = [...new Set(data.groups.map((g) => g.businessUnit))];
  const failed = build.error ?? remove.error;

  return (
    <>
      <PageHeader
        eyebrow="Back end · Department templates"
        sub={`A department's own version of a class's template, built only from its JDs, for departments that need what the class's template doesn't have — usually licenses. A department qualifies with ${data.minJds} or more JDs in a class. Authors find them under Department JDs.`}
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
      ) : null}

      {units.map((unit) => {
        const groups = data.groups.filter((g) => g.businessUnit === unit);
        const first = groups[0];
        return (
          <section className="mb-8" key={unit}>
            <h2 className="text-2xl font-bold">{first.unit ? `${first.unit} — ${first.unitName}` : first.unitName}</h2>
            <Card className="mt-3 overflow-x-auto p-0">
              <table className="table" data-testid={`groups-${first.unit || 'none'}`}>
                <thead>
                  <tr>
                    <th>Department</th>
                    <th>Class</th>
                    <th className="text-right">JDs</th>
                    <th>Licenses most require, not in the class&apos;s template</th>
                    <th>Template</th>
                  </tr>
                </thead>
                <tbody>
                  {groups.map((g) => {
                    const key = keyOf(g);
                    const busy = working === key && (build.isPending || remove.isPending);
                    const grown = g.templateId != null && g.jdCount > (g.templateJdCount ?? 0);
                    return (
                      <tr key={key}>
                        <td className="font-semibold">{g.department}</td>
                        <td>
                          <Link className="text-primary hover:underline" params={{ slug: g.slug }} to="/class/$slug">
                            {g.classTitle}
                          </Link>{' '}
                          <span className="tnum text-base-content/70">{g.ucJobCode}</span>
                        </td>
                        <td className="text-right tnum">{g.jdCount}</td>
                        <td>
                          {g.commonLicenses.length > 0 ? (
                            <ul className="list-disc pl-4">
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
                                  build.mutate({
                                    businessUnit: g.businessUnit,
                                    classProfileId: g.classProfileId,
                                    department: g.department,
                                  });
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
                  })}
                </tbody>
              </table>
            </Card>
          </section>
        );
      })}
    </>
  );
}
