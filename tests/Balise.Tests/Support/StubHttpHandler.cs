using System.Net;
using System.Text;

namespace Balise.Tests.Support;

/// <summary>Answers HTTP requests with prepared responses, in order, and records the requests.</summary>
public sealed class StubHttpHandler : HttpMessageHandler
{
    private readonly Queue<HttpResponseMessage> _responses = new();

    public List<(Uri Uri, string? Authorization)> Requests { get; } = [];

    /// <summary>The content sent with each request, or null for those without.</summary>
    public List<string?> Bodies { get; } = [];

    public void Respond(
        string content, HttpStatusCode status = HttpStatusCode.OK, params (string Name, string Value)[] headers)
    {
        var response = new HttpResponseMessage(status)
        {
            Content = new StringContent(content, Encoding.UTF8, "application/json"),
        };
        foreach (var (name, value) in headers)
        {
            response.Headers.Add(name, value);
        }

        _responses.Enqueue(response);
    }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add((request.RequestUri!, request.Headers.Authorization?.ToString()));
        Bodies.Add(request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken));
        return _responses.Dequeue();
    }
}
