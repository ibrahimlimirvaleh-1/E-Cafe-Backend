using ECafe.Domain.Exceptions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace ECafe.Api.Security;

public sealed class FeedbackRequestSizeFilter(IErrorMessageProvider messages) : IExceptionFilter
{
    /// <summary>Yalnız məxfi müraciət endpoint-ində Kestrel ölçü rəddini təhlükəsiz 413 cavabına çevirir; mətn saxlanmış sayılmır.</summary>
    public void OnException(ExceptionContext context)
    {
        if (context.Exception is not BadHttpRequestException { StatusCode: StatusCodes.Status413PayloadTooLarge }) return;
        context.Result = new ObjectResult(new { statusCode = StatusCodes.Status413PayloadTooLarge,
            code = ErrorCode.FeedbackInvalid.ToString(), message = messages.GetMessage(ErrorCode.FeedbackInvalid),
            traceId = context.HttpContext.TraceIdentifier }) { StatusCode = StatusCodes.Status413PayloadTooLarge };
        context.ExceptionHandled = true;
    }
}
