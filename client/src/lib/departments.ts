import type { DepartmentOption } from './contracts.ts';

/**
 * A department and its UCPath code fill each other wherever a JD names its department — the build
 * and the vacancy request (decided 2026-12-10).
 */

const same = (a: string, b: string) => a.trim().toLowerCase() === b.trim().toLowerCase();

/** The known department with this name, ignoring case. */
export const departmentNamed = (list: DepartmentOption[], name: string) => list.find((d) => same(d.name, name));

/** The known department with this code, ignoring case; none for a blank code. */
export const codeOf = (list: DepartmentOption[], code: string) =>
  code.trim() === '' ? undefined : list.find((d) => d.code !== '' && same(d.code, code));

/**
 * The code to go with a department just typed: its own when the list knows one; cleared when the
 * code held belonged to another known department; otherwise left as it is — a code the list
 * doesn't know is the author's own.
 */
export const pairedCode = (
  list: DepartmentOption[],
  department: string,
  currentCode: string
): { departmentCode?: string } => {
  const hit = departmentNamed(list, department);
  if (hit && hit.code !== '') {
    return { departmentCode: hit.code };
  }
  const held = codeOf(list, currentCode);
  return held && !same(held.name, department) ? { departmentCode: '' } : {};
};
