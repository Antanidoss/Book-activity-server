using System.Threading;
using System.Threading.Tasks;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Models;
using MediatR;
using Microsoft.EntityFrameworkCore;

namespace BookActivity.Domain.Commands.Feed;

internal sealed class GetPostImageHandler(IDbContext db) : IRequestHandler<GetPostImage, PostImage>
{
    public Task<PostImage> Handle(GetPostImage request, CancellationToken ct) =>
        db.PostImages.AsNoTracking().SingleOrDefaultAsync(i => i.PostId == request.PostId && i.Position == request.Position, ct);
}
