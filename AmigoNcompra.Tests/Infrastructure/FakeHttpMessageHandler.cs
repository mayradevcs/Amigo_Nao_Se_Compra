using System.Net;
using System.Text;

namespace AmigoNcompra.Tests.Infrastructure;

public sealed record CapturedHttpRequest(
    HttpMethod Method,
    Uri? RequestUri,
    string? Body,
    string? ContentType);

/// <summary>
/// Configurable <see cref="HttpMessageHandler"/> for intercepting outbound HTTP calls in tests.
/// </summary>
public sealed class FakeHttpMessageHandler : HttpMessageHandler
{
    private readonly List<CapturedHttpRequest> _requests = [];
    private readonly Lock _syncLock = new();

    public Func<HttpRequestMessage, string?, CancellationToken, Task<HttpResponseMessage>> Responder { get; set; } =
        (_, _, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));

    public IReadOnlyList<CapturedHttpRequest> Requests
    {
        get
        {
            lock (_syncLock)
            {
                return [.. _requests];
            }
        }
    }

    public void Reset(Func<HttpRequestMessage, string?, CancellationToken, Task<HttpResponseMessage>>? defaultResponder = null)
    {
        lock (_syncLock)
        {
            _requests.Clear();
        }

        if (defaultResponder is not null)
        {
            Responder = defaultResponder;
        }
    }

    public void ReturnJson(HttpStatusCode statusCode, string json)
    {
        Responder = (_, _, _) => Task.FromResult(new HttpResponseMessage(statusCode)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        });
    }

    public void ReturnStatus(HttpStatusCode statusCode)
    {
        Responder = (_, _, _) => Task.FromResult(new HttpResponseMessage(statusCode));
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        string? body = null;
        if (request.Content is not null)
        {
            body = await request.Content.ReadAsStringAsync(cancellationToken);
        }

        var captured = new CapturedHttpRequest(
            request.Method,
            request.RequestUri,
            body,
            request.Content?.Headers.ContentType?.MediaType);

        lock (_syncLock)
        {
            _requests.Add(captured);
        }

        return await Responder(request, body, cancellationToken);
    }
}
