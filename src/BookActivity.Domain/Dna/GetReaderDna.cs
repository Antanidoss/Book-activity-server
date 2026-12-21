using MediatR;
using System;

namespace BookActivity.Domain.Dna;

public sealed record GetReaderDna(Guid UserId) : IRequest<ReaderDna>;
