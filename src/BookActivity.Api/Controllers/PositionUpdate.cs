namespace BookActivity.Api.Controllers;

public sealed record PositionUpdate(Guid FileVersion, Guid PositionVersion, string Position, double Fraction,
    int? Page = null, Guid? SessionId = null);
