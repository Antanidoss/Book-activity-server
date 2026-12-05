using BookActivity.Domain.Commands.CategoryCommands.CreateCategory;
using BookActivity.Shared.Constants;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace BookActivity.Api.Controllers;

public sealed class CreateCategory
{
    public string Title
    {
        get; set;
    }
}
