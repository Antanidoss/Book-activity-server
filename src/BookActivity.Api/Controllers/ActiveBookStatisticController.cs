using BookActivity.Api.Common.Constants;
using BookActivity.Api.Common.Extansions;
using BookActivity.Api.Common.Models;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Queries.ActiveBookStatisticQueries.GetActiveBooksStatistic;
using BookActivity.Domain.Queries.ActiveBookStatisticQueries.GetActiveBooksStatisticByDay;
using BookActivity.Shared.Models;
using Microsoft.AspNetCore.Mvc;

namespace BookActivity.Api.Controllers
{
    [Route(ApiConstants.ActiveBookStatisticService)]
    public sealed class ActiveBookStatisticController : BaseController
    {
        private readonly IMediatorHandler _mediator;

        public ActiveBookStatisticController(IMediatorHandler mediator, IServiceProvider serviceProvider)
            : base(serviceProvider.GetService<CurrentUser>())
        {
            _mediator = mediator;
        }

        [HttpGet(ApiConstants.GetActiveBooksStaticMethod)]
        public async Task<ActionResult<ActiveBooksStatistic>> GetActiveBooksStatisticsAsync(
            Guid? userId, bool calendarOnly = false)
        {
            if (!userId.HasValue && _currentUser == null)
            {
                return Unauthorized();
            }

            return await _mediator.SendQueryAsync(
                new GetActiveBookStatisticQuery(userId ?? _currentUser.Id, calendarOnly));
        }

        [HttpGet(ApiConstants.GetActiveBooksStatisticByDayMethod)]
        public async Task<ActionResult<ApiResult<IEnumerable<ActiveBookStatisticByDay>>>> GetActiveBooksStatisticByDayAsync(
            DateTime? day, Guid? userId)
        {
            if (!userId.HasValue && _currentUser == null)
                return Unauthorized();
            if (!ModelState.IsValid || !day.HasValue || day.Value.Date == DateTime.MaxValue.Date)
                return BadRequest("A valid day before 9999-12-31 is required.");

            return (await _mediator.SendQueryAsync(
                new GetActiveBooksStatisticByDayQuery(day.Value, userId ?? _currentUser.Id))).ToApiResult();
        }
    }
}
