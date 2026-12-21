using MediatR;

namespace BookActivity.Api.Dna;

public sealed record AnalyzeBook(int DailyLimit) : IRequest<bool>;
