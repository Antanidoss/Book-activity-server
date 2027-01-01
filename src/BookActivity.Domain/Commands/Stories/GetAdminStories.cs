using MediatR;

namespace BookActivity.Domain.Commands.Stories;

public sealed record GetAdminStories : IRequest<AdminStorySummary[]>;
