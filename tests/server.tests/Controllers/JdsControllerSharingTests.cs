using System.Security.Claims;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Server.Controllers;
using Server.Core.Data;
using Server.Core.Domain;
using Server.Core.Jd;
using Server.Helpers;

namespace Server.Tests.Controllers;

/// <summary>Whether and how a JD is shared is its author's alone: an admin reading it sees neither.</summary>
public class JdsControllerSharingTests
{
    private static async Task<(AppDbContext Db, int JdId)> Seed()
    {
        var db = TestDbContextFactory.CreateInMemory();
        var profile = new ClassProfile { Slug = "009605-lab-ast-1", Title = "Lab Ast 1", UcJobCode = "009605" };
        var alice = new AppUser { NameIdentifier = "alice", DisplayName = "Alice" };
        var admin = new AppUser { NameIdentifier = "admin", DisplayName = "Admin" };
        db.AddRange(profile, alice, admin);
        await db.SaveChangesAsync();

        var jd = new AuthoredJd
        {
            ClassProfileId = profile.Id, Title = "Lab Ast 1", UcJobCode = "009605", CreatedByUserId = alice.Id,
            Status = AuthoredJdStatus.Ready, AssembledAt = DateTimeOffset.UtcNow, DraftState = "{}", ShareKey = Guid.NewGuid(),
        };
        db.AuthoredJds.Add(jd);
        await db.SaveChangesAsync();
        return (db, jd.Id);
    }

    private static JdsController As(AppDbContext db, string nameIdentifier, params string[] roles)
    {
        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, nameIdentifier) };
        claims.AddRange(roles.Select(r => new Claim(ClaimTypes.Role, r)));
        return new JdsController(new AuthoredJdStore(db), db)
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test")) },
            },
        };
    }

    [Fact]
    public async Task The_author_sees_the_share_and_an_admin_does_not()
    {
        var (db, id) = await Seed();

        var mine = (SavedJd)((OkObjectResult)await As(db, "alice", AppRoles.Author).Get(id, default)).Value!;
        mine.CanShare.Should().BeTrue();
        mine.ShareKey.Should().NotBeNull();

        var admins = (SavedJd)((OkObjectResult)await As(db, "admin", AppRoles.Admin, AppRoles.Author).Get(id, default)).Value!;
        admins.CanShare.Should().BeFalse();
        admins.ShareKey.Should().BeNull();

        (await As(db, "admin", AppRoles.Admin, AppRoles.Author).Share(id, default)).Should().BeOfType<NotFoundObjectResult>();
        (await As(db, "admin", AppRoles.Admin, AppRoles.Author).StopSharing(id, default)).Should().BeOfType<NotFoundObjectResult>();
    }
}
