using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace Balise.Core.Providers;

/// <summary>Sends requests to the REST API of a provider, and turns failures into messages for the user.</summary>
/// <param name="httpClient">Must not follow redirects.</param>
/// <param name="name">The name of the provider, as shown to the user.</param>
/// <param name="host">The only host that requests, and with them the token, are sent to.</param>
/// <param name="subject">What is read, as shown to the user.</param>
/// <param name="scope">The access that a token needs for that.</param>
internal sealed class ProviderApi(
    HttpClient httpClient, string name, string host, string subject, string scope, JsonSerializerOptions jsonOptions)
{
    public Task<(T Content, HttpResponseHeaders Headers)> GetAsync<T>(
        Uri uri, AuthenticationHeaderValue? authorization, CancellationToken cancellationToken) =>
        SendAsync<T>(HttpMethod.Get, uri, authorization, null, cancellationToken);

    /// <param name="body">Sent as JSON.</param>
    public Task<(T Content, HttpResponseHeaders Headers)> PostAsync<T>(
        Uri uri, AuthenticationHeaderValue? authorization, object body, CancellationToken cancellationToken) =>
        SendAsync<T>(HttpMethod.Post, uri, authorization, JsonContent.Create(body, options: jsonOptions), cancellationToken);

    private async Task<(T Content, HttpResponseHeaders Headers)> SendAsync<T>(
        HttpMethod method,
        Uri uri,
        AuthenticationHeaderValue? authorization,
        HttpContent? body,
        CancellationToken cancellationToken)
    {
        // Links to next pages can come from a response. The token must not go anywhere else.
        if (uri.Scheme != Uri.UriSchemeHttps || uri.Host != host)
        {
            throw new ProviderException($"{name} returned a link to an unexpected address.");
        }

        using var request = new HttpRequestMessage(method, uri) { Content = body };
        request.Headers.Authorization = authorization;
        try
        {
            using var response = await httpClient.SendAsync(request, cancellationToken);
            if (response.StatusCode != HttpStatusCode.OK)
            {
                throw new ProviderException(Describe(response.StatusCode));
            }

            var content = await response.Content.ReadFromJsonAsync<T>(jsonOptions, cancellationToken)
                ?? throw new ProviderException($"{name} returned an unexpected response.");
            return (content, response.Headers);
        }
        catch (JsonException exception)
        {
            throw new ProviderException($"{name} returned an unexpected response.", exception);
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException
            || (exception is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw new ProviderException($"{name} could not be reached.", exception);
        }
    }

    private string Describe(HttpStatusCode status) => status switch
    {
        HttpStatusCode.TooManyRequests =>
            $"The request limit of {name} was reached. The import continues at the next sync.",

        // Azure DevOps sends requests without a valid token to its sign-in page.
        HttpStatusCode.Unauthorized or HttpStatusCode.Redirect or HttpStatusCode.NonAuthoritativeInformation =>
            $"{name} did not accept the access token.",
        HttpStatusCode.Forbidden or HttpStatusCode.NotFound =>
            $"No access to {subject}. The access token needs the scope {scope}.",
        _ => $"{name} returned an error ({(int)status}).",
    };
}
