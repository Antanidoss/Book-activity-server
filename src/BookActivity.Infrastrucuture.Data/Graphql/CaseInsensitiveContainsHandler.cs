using System;
using System.Linq.Expressions;
using BookActivity.Domain.Models;
using HotChocolate.Data.Filters;
using HotChocolate.Data.Filters.Expressions;
using HotChocolate.Language;
using HotChocolate.Types;

namespace BookActivity.Infrastructure.Data.Graphql;

public sealed class CaseInsensitiveContainsHandler : QueryableStringOperationHandler
{
    public CaseInsensitiveContainsHandler(InputParser inputParser) : base(inputParser) { }

    protected override int Operation => DefaultFilterOperations.Contains;

    public override Expression HandleOperation(QueryableFilterContext context, IFilterOperationField field,
        IValueNode value, object parsedValue)
    {
        var property = context.GetInstance();
        if (parsedValue is string search)
        {
            var catalogField = property is MemberExpression member &&
                ((member.Member.DeclaringType == typeof(Book) && member.Member.Name == nameof(Book.Title)) ||
                 (member.Member.DeclaringType == typeof(Category) && member.Member.Name == nameof(Category.Title)) ||
                 (member.Member.DeclaringType == typeof(Author) &&
                  member.Member.Name is nameof(Author.FirstName) or nameof(Author.Surname)
                      or nameof(Author.OriginalName)));
            var text = catalogField ? Expression.Call(property, nameof(string.ToLower), Type.EmptyTypes) : property;
            var term = catalogField ? search.ToLower() : search;
            return Expression.AndAlso(
                Expression.NotEqual(property, Expression.Constant(null, typeof(string))),
                Expression.Call(text,
                    nameof(string.Contains), Type.EmptyTypes, Expression.Constant(term)));
        }

        throw new InvalidOperationException();
    }
}

