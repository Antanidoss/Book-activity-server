using Ardalis.Result;
using BookActivity.Domain.Models;
using BookActivity.Shared.Models;
using MediatR;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace BookActivity.Domain.Queries.AppUserQueries.AuthenticationUser;

internal sealed class AuthenticationUserQueryHandler : IRequestHandler<AuthenticationUserQuery,
    Result<AuthenticationResult>>
{
    private readonly UserManager<AppUser> _userManager;
    private readonly SignInManager<AppUser> _signInManager;

    public AuthenticationUserQueryHandler(UserManager<AppUser> userManager, SignInManager<AppUser> signInManager)
    {
        _userManager = userManager;
        _signInManager = signInManager;
    }

    public async Task<Result<AuthenticationResult>> Handle(AuthenticationUserQuery request,
        CancellationToken cancellationToken)
    {
        const string failure = "Invalid email or password.";
        if (!new AuthenticationUserQueryValidation().Validate(request).IsValid)
            return Result<AuthenticationResult>.Error(failure);

        var user = await _userManager.FindByEmailAsync(request.Email.Trim());
        if (user == null)
            return Result<AuthenticationResult>.Error(failure);

        var result = await _signInManager.CheckPasswordSignInAsync(user, request.Password, lockoutOnFailure: true);
        if (!result.Succeeded)
            return Result<AuthenticationResult>.Error(failure);

        await _signInManager.SignInAsync(user, new AuthenticationProperties
        {
            IsPersistent = request.RememberMe,
            ExpiresUtc = DateTimeOffset.UtcNow.Add(
                request.RememberMe ? TimeSpan.FromDays(7) : TimeSpan.FromMinutes(30)),
            AllowRefresh = false
        });
        var roles = await _userManager.GetRolesAsync(user);
        return new AuthenticationResult(user.Id, user.UserName, user.Email, user.AvatarImage,
            System.Linq.Enumerable.ToArray(roles));
    }
}
