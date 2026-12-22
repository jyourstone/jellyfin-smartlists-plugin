using Jellyfin.Plugin.SmartLists.Api.Filters;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;

namespace Jellyfin.Plugin.SmartLists.Tests.Api.Filters;

/// <summary>
/// The two gates of <see cref="SmartListsProblemDetailsAttribute"/> the main tests (in DateUtilsAndFilterTests) do
/// not reach: no context, and a result that MVC has already executed.
/// </summary>
public class SmartListsProblemDetailsEdgeTests
{
    [Fact]
    public void NoContext_IsIgnored()
    {
        new SmartListsProblemDetailsAttribute().OnResultExecuting(null!);
    }

    [Fact]
    public void AfterExecution_TheResultIsLeftAsWritten()
    {
        var body = new { message = "Invalid list ID format" };
        var result = new BadRequestObjectResult(body);
        var context = new ResultExecutedContext(
            new ActionContext(new DefaultHttpContext(), new RouteData(), new ActionDescriptor()),
            [],
            result,
            controller: new object());

        new SmartListsProblemDetailsAttribute().OnResultExecuted(context);

        Assert.Same(body, result.Value);
    }
}
