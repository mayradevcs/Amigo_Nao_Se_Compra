using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;

namespace AmigoNcompra.Tests.Infrastructure;

/// <summary>
/// Allows tests to isolate per-IP rate-limiting partitions by sending an <c>X-Test-Ip</c> header.
/// </summary>
public sealed class TestClientIpStartupFilter : IStartupFilter
{
    public const string HeaderName = "X-Test-Ip";

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
    {
        return app =>
        {
            app.Use(async (context, nextMiddleware) =>
            {
                if (context.Request.Headers.TryGetValue(HeaderName, out var ipHeader)
                    && IPAddress.TryParse(ipHeader.ToString(), out var parsedIp))
                {
                    context.Connection.RemoteIpAddress = parsedIp;
                }

                await nextMiddleware();
            });

            next(app);
        };
    }
}
