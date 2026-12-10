using System.Linq;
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
        request.Position == null
            ? db.Posts.AsNoTracking().Where(p => p.Id == request.PostId && p.CoverContentType != null)
                .Select(p => new PostImage { Data = p.CoverData, ContentType = p.CoverContentType }).SingleOrDefaultAsync(ct)
            : db.PostImages.AsNoTracking().SingleOrDefaultAsync(i => i.PostId == request.PostId && i.Position == request.Position, ct);
}
