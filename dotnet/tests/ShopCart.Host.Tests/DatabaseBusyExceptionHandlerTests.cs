using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ShopCart.Host.Infrastructure;
using ShopCart.WebKernel;
using Shouldly;

namespace ShopCart.Host.Tests;

public sealed class DatabaseBusyExceptionHandlerTests
{
    private readonly DatabaseBusyExceptionHandler _handler = new(NullLogger<DatabaseBusyExceptionHandler>.Instance);

    [Fact]
    public async Task Answers_503_with_a_wait_when_the_retries_ran_out()
    {
        var context = NewContext();

        var handled = await _handler.TryHandleAsync(context, new RetryLimitExceededException("gave up"), TestContext.Current.CancellationToken);

        handled.ShouldBeTrue();
        context.Response.StatusCode.ShouldBe(StatusCodes.Status503ServiceUnavailable);
        context.Response.Headers.RetryAfter.ToString().ShouldBe("1");
        context.Response.Body.Position = 0;
        (await new StreamReader(context.Response.Body).ReadToEndAsync(TestContext.Current.CancellationToken)).ShouldContain("SERVICE_BUSY");
    }

    [Fact]
    public async Task Answers_503_when_the_service_itself_cannot_keep_up()
    {
        var context = NewContext();

        var handled = await _handler.TryHandleAsync(context, new ServiceBusyException("no slot"), TestContext.Current.CancellationToken);

        handled.ShouldBeTrue();
        context.Response.StatusCode.ShouldBe(StatusCodes.Status503ServiceUnavailable);
    }

    [Fact]
    public async Task Leaves_every_other_failure_to_the_next_handler()
    {
        var context = NewContext();

        (await _handler.TryHandleAsync(context, new InvalidOperationException("a bug"), TestContext.Current.CancellationToken)).ShouldBeFalse();
        context.Response.StatusCode.ShouldBe(StatusCodes.Status200OK);
    }

    private static DefaultHttpContext NewContext() =>
        new()
        {
            RequestServices = new ServiceCollection().AddLogging().BuildServiceProvider(),
            Response = { Body = new MemoryStream() },
        };
}
