using BookActivity.Domain.Models;
using BookActivity.Infrastructure.Data.EF;
using BookActivity.Infrastructure.Data.Intefaces;
using BookActivity.Shared.Constants;
using BookActivity.Shared.Helpers;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace BookActivity.Initialization
{
    internal sealed class DbInitializer : IDbInitializer
    {
        private readonly IHostEnvironment _environment;
        private readonly IConfiguration _configuration;

        public DbInitializer(IHostEnvironment environment, IConfiguration configuration)
        {
            _environment = environment;
            _configuration = configuration;
        }

        public async Task InitializeAsync(
            BookActivityContext context, UserManager<AppUser> userManager, RoleManager<AppRole> roleManager)
        {
            if (_environment.IsProduction())
            {
                await AddProductionUsersAsync(context, userManager, roleManager);
                return;
            }

            await new CatalogImporter().ImportAsync(context, Path.Combine(AppContext.BaseDirectory, "SeedData"));

            if (_environment.IsDevelopment() && _configuration.GetValue<bool>("SeedDemoUsers"))
            {
                await AddUsersAsync(userManager, roleManager);
                await DemoActivitySeeder.AddDemoActivityAsync(context);
            }

            await context.SaveChangesAsync();
        }

        private async Task AddProductionUsersAsync(
            BookActivityContext context, UserManager<AppUser> users, RoleManager<AppRole> roles)
        {
            var accounts = new[]
            {
                (Name: "Admin", Role: "Admin", Key: "Admin"),
                (Name: "Редакция", Role: "User", Key: "Editorial")
            };

            await using var transaction = await context.Database.BeginTransactionAsync();
            foreach (var account in accounts)
            {
                var email = _configuration[$"ProductionAccounts:{account.Key}:Email"];
                var password = _configuration[$"ProductionAccounts:{account.Key}:Password"];
                if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
                {
                    throw new InvalidOperationException($"Production account {account.Key} credentials are required.");
                }

                var existing = await users.FindByNameAsync(account.Name);
                if (existing != null)
                {
                    if (!string.Equals(existing.Email, email, StringComparison.OrdinalIgnoreCase) ||
                        !await users.IsInRoleAsync(existing, account.Role))
                    {
                        throw new InvalidOperationException($"Production account {account.Key} conflicts with an existing user.");
                    }

                    continue;
                }

                if (!await roles.RoleExistsAsync(account.Role))
                {
                    EnsureSucceeded(await roles.CreateAsync(new AppRole { Name = account.Role }));
                }

                var user = new AppUser(account.Name, email);
                EnsureSucceeded(await users.CreateAsync(user, password));
                EnsureSucceeded(await users.AddToRoleAsync(user, account.Role));
            }

            await transaction.CommitAsync();
        }

        private static void EnsureSucceeded(IdentityResult result)
        {
            if (!result.Succeeded)
            {
                throw new InvalidOperationException(string.Join(", ", result.Errors.Select(error => error.Description)));
            }
        }

        private async Task AddUsersAsync(UserManager<AppUser> userManager, RoleManager<AppRole> roleManager)
        {
            AppUser admin = new("Admin", GetImageData("Man with beard.jpg"), "adminBookActivity@gmail.com");
            await userManager.CreateAsync(admin, "adminPassword123#");

            AppRole adminRole = new()
            {
                Name = RoleNamesConstants.Admin
            };
            await roleManager.CreateAsync(adminRole);
            await userManager.AddToRoleAsync(admin, RoleNamesConstants.Admin);

            const string password = "Password123#";

            await userManager.CreateAsync(
                new AppUser("Nastya", GetImageData("Women red.jpg"), "nastyaBookActivity@gmail.com") { IsDemo = true },
                password);
            await userManager.CreateAsync(
                new AppUser("Nikita", GetImageData("Nikita.jpeg"), "nikitaBookActivity@gmail.com") { IsDemo = true },
                password);
            await userManager.CreateAsync(
                new AppUser("Vlad", GetImageData("Vlad.jpeg"), "vladBookActivity@gmail.com") { IsDemo = true },
                password);
            await userManager.CreateAsync(
                new AppUser("Evelina", GetImageData("Evelina.jpeg"), "evelinaBookActivity@gmail.com") { IsDemo = true },
                password);
            await userManager.CreateAsync(
                new AppUser("Anton", GetImageData("Anton.jpeg"), "antonBookActivity@gmail.com") { IsDemo = true },
                password);
            await userManager.CreateAsync(
                new AppUser("Jeck", GetImageData("Jeck.jpeg"), "jeckBookActivity@gmail.com") { IsDemo = true },
                password);
            await userManager.CreateAsync(
                new AppUser("Tony", GetImageData("Tony.jpeg"), "tonyBookActivity@gmail.com") { IsDemo = true },
                password);
            await userManager.CreateAsync(
                new AppUser("Andrew", GetImageData("Andrew.jpeg"), "andrewBookActivity@gmail.com") { IsDemo = true },
                password);
            await userManager.CreateAsync(
                new AppUser("Mila", GetImageData("Women red.jpg"), "milaBookActivity@gmail.com") { IsDemo = true },
                password);
            await userManager.CreateAsync(
                new AppUser("Dmitry", GetImageData("Man with beard.jpg"),
                    "dmitryBookActivity@gmail.com")
                {
                    IsDemo = true
                },
                password);
            await userManager.CreateAsync(
                new AppUser("Olga", GetImageData("Evelina.jpeg"), "olgaBookActivity@gmail.com") { IsDemo = true },
                password);
            await userManager.CreateAsync(
                new AppUser("Maxim", GetImageData("Nikita.jpeg"), "maximBookActivity@gmail.com") { IsDemo = true },
                password);
        }

        private byte[] GetImageData(string imageName)
        {
            var imagePath = Path.Combine(AssemblyHelper.CurrentAssemblyDirectory, "Images", imageName);

            return File.ReadAllBytes(imagePath);
        }
    }
}
