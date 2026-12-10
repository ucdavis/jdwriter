using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Server.Core.Domain;
using Server.Core.Profiles;
using Server.Helpers;

namespace Server.Controllers;

/// <summary>
/// Department templates for authors (decided 2026-12-10): the "Department JDs" section lists every
/// one built, by unit — Med first — then department, each opening the build at
/// /class/{slug}?dept={id}.
/// </summary>
[ApiController]
[Route("api/departments")]
[Authorize(Roles = AppRoles.Author)]
public class DepartmentsController : ApiControllerBase
{
    private readonly DepartmentTemplates _templates;

    public DepartmentsController(DepartmentTemplates templates) => _templates = templates;

    [HttpGet]
    public async Task<IActionResult> List(CancellationToken ct)
    {
        var built = (await _templates.GroupsAsync(ct)).Where(g => g.TemplateId != null);
        return Ok(new
        {
            units = built
                .GroupBy(g => g.BusinessUnit)
                .Select(u => new
                {
                    BusinessUnit = u.Key,
                    Unit = BusinessUnits.Short(u.Key),
                    UnitName = BusinessUnits.Name(u.Key),
                    Templates = u.Select(g => new
                    {
                        Id = g.TemplateId,
                        g.Department,
                        g.Label,
                        g.Slug,
                        g.ClassTitle,
                        g.UcJobCode,
                        JdCount = g.TemplateJdCount,
                    }),
                }),
        });
    }
}

/// <summary>
/// Department templates for admins: which groups qualify (more than three JDs of one department of
/// one unit in a class), and building, rebuilding or removing a template. Building is several model
/// calls, so it is one group at a time, on request.
/// </summary>
[ApiController]
[Route("api/admin/department-templates")]
[Authorize(Roles = AppRoles.Admin)]
public class DepartmentTemplatesController : ApiControllerBase
{
    private readonly DepartmentTemplates _templates;

    public DepartmentTemplatesController(DepartmentTemplates templates) => _templates = templates;

    public sealed class BuildRequest
    {
        public int ClassProfileId { get; set; }
        public string BusinessUnit { get; set; } = "";
        public string Department { get; set; } = "";
    }

    [HttpGet]
    public async Task<IActionResult> Groups(CancellationToken ct) =>
        Ok(new { minJds = DepartmentTemplates.MinJds, groups = await _templates.GroupsAsync(ct) });

    /// <summary>Build a department's template, or rebuild it from its JDs as they are now.</summary>
    [HttpPost]
    [Microsoft.AspNetCore.RateLimiting.EnableRateLimiting(WebHardening.ModelPolicy)]
    public async Task<IActionResult> Build(BuildRequest body, CancellationToken ct)
    {
        try
        {
            var template = await _templates.BuildAsync(body.ClassProfileId, body.BusinessUnit, body.Department, ct);
            return Ok(new { id = template.Id, template.JdCount, label = BusinessUnits.Label(template.BusinessUnit, template.Department) });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
    }

    /// <summary>Remove a template. JDs written from it keep their text and reopen on the class's envelope.</summary>
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Remove(int id, CancellationToken ct) =>
        await _templates.RemoveAsync(id, ct)
            ? Ok(new { ok = true })
            : NotFound(new { message = "That department template was not found." });
}
