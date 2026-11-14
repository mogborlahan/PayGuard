using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using PayGuard.Shared.DTOs;

namespace PayGuard.AdminApi.Infrastructure;

public sealed class ErrorResponseFormatFilter : IAsyncResultFilter
{
    public async Task OnResultExecutionAsync(ResultExecutingContext context, ResultExecutionDelegate next)
    {
        if (context.Result is ObjectResult result && result.Value is ErrorResponse error && error.StatusCode >= 400)
            result.Value = error.AsUserFacing();

        await next();
    }
}
