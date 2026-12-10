import { renderRoute, setupRouteTest } from '@/test/renderRoute.tsx';
import { testServer } from '@/test/mswUtils.ts';
import { fillDepartment } from '@/test/build.ts';
import type { BuildRequest, DepartmentGroupsResponse, DepartmentTemplatesResponse } from '@/lib/contracts.ts';
import { screen, waitFor, within } from '@testing-library/react';
import { userEvent } from '@testing-library/user-event';
import { http, HttpResponse } from 'msw';
import { describe, expect, it, vi } from 'vitest';

const SLUG = '009605-lab-ast-1';

// Synthetic: the shape of the department templates, none of the corpus's content.
const templates: DepartmentTemplatesResponse = {
  units: [
    {
      businessUnit: 'DVMED',
      templates: [
        { classTitle: 'Lab Ast 1', department: 'Int Med Cardiology', id: 5, jdCount: 6, label: 'Med: Int Med Cardiology', slug: SLUG, ucJobCode: '009605' },
        { classTitle: 'Lab Ast 1', department: 'Pediatrics', id: 6, jdCount: 4, label: 'Med: Pediatrics', slug: SLUG, ucJobCode: '009605' },
      ],
      unit: 'Med',
      unitName: 'UC Davis Health',
    },
    {
      businessUnit: 'DVCMP',
      templates: [
        { classTitle: 'Lab Ast 1', department: 'Plant Sciences', id: 7, jdCount: 52, label: 'Cmp: Plant Sciences', slug: SLUG, ucJobCode: '009605' },
      ],
      unit: 'Cmp',
      unitName: 'Campus',
    },
  ],
};

describe('department JDs', () => {
  setupRouteTest();

  it('says there are none yet', async () => {
    renderRoute({ initialPath: '/departments' });

    expect(await screen.findByTestId('departments-empty')).toHaveTextContent('more than three job descriptions');
  });

  it('lists department templates by unit, Med first, and searches them', async () => {
    const user = userEvent.setup();
    testServer.use(http.get('/api/departments', () => HttpResponse.json(templates)));
    renderRoute({ initialPath: '/departments' });

    const headings = await screen.findAllByRole('heading', { level: 2 });
    expect(headings.map((h) => h.textContent)).toEqual(['Med — UC Davis Health', 'Cmp — Campus']);
    expect(within(screen.getByTestId('unit-Med')).getByText('Int Med Cardiology')).toBeInTheDocument();
    expect(within(screen.getByTestId('unit-Med')).getAllByRole('link', { name: 'Lab Ast 1' })[0]).toHaveAttribute(
      'href',
      `/class/${SLUG}?dept=5`
    );

    await user.type(screen.getByRole('searchbox', { name: 'Search department templates' }), 'pediatrics');
    expect(screen.queryByTestId('unit-Cmp')).not.toBeInTheDocument();
    expect(within(screen.getByTestId('unit-Med')).queryByText('Int Med Cardiology')).not.toBeInTheDocument();
    expect(screen.getByText('Pediatrics')).toBeInTheDocument();
  });

  it('builds from a department template: named on the page, and sent with every check', async () => {
    const user = userEvent.setup();
    let sent: BuildRequest | null = null;
    testServer.use(
      http.post('/api/build/check', async ({ request }) => {
        sent = (await request.json()) as BuildRequest;
        return HttpResponse.json({ rationale: 'Nothing was added.', verdict: 'in-envelope' });
      })
    );
    renderRoute({ initialPath: `/class/${SLUG}?dept=5` });

    expect(await screen.findByText('Department template · Med: Int Med Cardiology')).toBeInTheDocument();
    expect(screen.getByText('Med: Int Med Cardiology template · built from 6 job descriptions')).toBeInTheDocument();
    expect(screen.getByRole('link', { name: "Use the class's template instead" })).toHaveAttribute('href', `/class/${SLUG}`);
    expect(screen.queryByRole('button', { name: /^Built from/ })).not.toBeInTheDocument();

    await fillDepartment(user);
    await user.click(screen.getByRole('button', { name: 'Check my duties' }));
    await waitFor(() => expect(sent).not.toBeNull());
    expect(sent!.departmentTemplateId).toBe(5);
    expect(sent!.slug).toBe(SLUG);
  });

  it('builds from the class’s own template without one', async () => {
    const user = userEvent.setup();
    let sent: BuildRequest | null = null;
    testServer.use(
      http.post('/api/build/check', async ({ request }) => {
        sent = (await request.json()) as BuildRequest;
        return HttpResponse.json({ rationale: 'Nothing was added.', verdict: 'in-envelope' });
      })
    );
    renderRoute({ initialPath: `/class/${SLUG}` });

    await fillDepartment(user);
    await user.click(await screen.findByRole('button', { name: 'Check my duties' }));
    await waitFor(() => expect(sent).not.toBeNull());
    expect(sent!.departmentTemplateId).toBeNull();
  });
});

const groups: DepartmentGroupsResponse = {
  groups: [
    {
      businessUnit: 'DVMED', classProfileId: 1, classTitle: 'Lab Ast 1', commonLicenses: ['ACLS certification'],
      department: 'Int Med Cardiology', jdCount: 6, label: 'Med: Int Med Cardiology', qualifies: true, slug: SLUG,
      templateId: null, templateJdCount: null, templateUpdatedAt: null, ucJobCode: '009605', unit: 'Med', unitName: 'UC Davis Health',
    },
    {
      businessUnit: 'DVCMP', classProfileId: 1, classTitle: 'Lab Ast 1', commonLicenses: [],
      department: 'Plant Sciences', jdCount: 54, label: 'Cmp: Plant Sciences', qualifies: true, slug: SLUG,
      templateId: 7, templateJdCount: 52, templateUpdatedAt: '2026-12-10T00:00:00Z', ucJobCode: '009605', unit: 'Cmp', unitName: 'Campus',
    },
  ],
  minJds: 4,
};

describe('department templates in the back end', () => {
  setupRouteTest();

  it('lists the groups that qualify by unit, creates one, and offers to rebuild one that has grown', async () => {
    const user = userEvent.setup();
    const built: unknown[] = [];
    testServer.use(
      http.get('/api/admin/department-templates', () => HttpResponse.json(groups)),
      http.post('/api/admin/department-templates', async ({ request }) => {
        built.push(await request.json());
        return HttpResponse.json({ id: 8, jdCount: 6, label: 'Med: Int Med Cardiology' });
      })
    );
    renderRoute({ initialPath: '/backend/departments' });

    const med = await screen.findByTestId('groups-Med');
    expect(med).toHaveTextContent('ACLS certification');
    const cmp = screen.getByTestId('groups-Cmp');
    expect(cmp).toHaveTextContent('Built from 52');
    expect(cmp).toHaveTextContent('2 new');
    expect(within(cmp).getByRole('button', { name: 'Rebuild' })).toBeInTheDocument();

    await user.click(within(med).getByRole('button', { name: 'Create' }));
    await waitFor(() =>
      expect(built).toEqual([{ businessUnit: 'DVMED', classProfileId: 1, department: 'Int Med Cardiology' }])
    );
  });

  it('removes a template after confirming', async () => {
    const user = userEvent.setup();
    const removed: string[] = [];
    vi.spyOn(window, 'confirm').mockReturnValue(true);
    testServer.use(
      http.get('/api/admin/department-templates', () => HttpResponse.json(groups)),
      http.delete('/api/admin/department-templates/:id', ({ params }) => {
        removed.push(String(params.id));
        return HttpResponse.json({ ok: true });
      })
    );
    renderRoute({ initialPath: '/backend/departments' });

    await user.click(within(await screen.findByTestId('groups-Cmp')).getByRole('button', { name: 'Remove' }));
    await waitFor(() => expect(removed).toEqual(['7']));
  });
});
