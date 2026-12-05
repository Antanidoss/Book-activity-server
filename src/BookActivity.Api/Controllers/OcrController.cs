using BookActivity.Api.Common.Constants;
using BookActivity.Api.Common.Extansions;
using BookActivity.Api.Common.Models;
using BookActivity.Application.Extensions;
using BookActivity.Domain.Interfaces;
using BookActivity.Domain.Queries.OcrQueries.GetTextOnImage;
using Microsoft.AspNetCore.Mvc;

namespace BookActivity.Api.Controllers
{
    [Route(ApiConstants.OcrService)]
    public class OcrController : BaseController
    {
        private readonly IMediatorHandler _mediator;

        public OcrController(IMediatorHandler mediator)
        {
            _mediator = mediator;
        }

        [HttpPost(ApiConstants.GetTextOnImageMethod)]
        public async Task<ActionResult<ApiResult<string>>> GetTextOnImageAsync(IFormFile image)
        {
            if (image == null || image.Length == 0)
                return BadRequest(new
                {
                    errorCode = 4001
                });

            var query = new GetTextOnImageQuery(image.ConvertToBuffer(), Path.GetExtension(image.FileName));
            return (await _mediator.SendQueryAsync(query)).ToApiResult();
        }
    }
}
