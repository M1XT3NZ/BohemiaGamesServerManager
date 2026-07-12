using BohemiaServerManager.Infrastructure.Data;
using Microsoft.AspNetCore.Identity;

namespace BohemiaServerManager.Web.Services;

public static class IdentitySeeder
{
    private static readonly string[] Roles = ["Administrator", "Server Manager", "Operator", "Viewer"];

    public static async Task SeedAsync(IServiceProvider services)
    {
        var roleManager = services.GetRequiredService<RoleManager<IdentityRole>>();
        foreach (var role in Roles)
        {
            if (!await roleManager.RoleExistsAsync(role))
            {
                await roleManager.CreateAsync(new IdentityRole(role));
            }
        }

        var userManager = services.GetRequiredService<UserManager<ApplicationUser>>();
        if (userManager.Users.Any())
        {
            return;
        }

        var admin = new ApplicationUser
        {
            UserName = "admin",
            EmailConfirmed = false,
            DisplayName = "Administrator"
        };

        var result = await userManager.CreateAsync(admin, "admin1234");
        if (result.Succeeded)
        {
            await userManager.AddToRoleAsync(admin, "Administrator");
        }
    }
}
