using System.Net;

namespace BabyMonitor.Infrastructure.Updates;

/// <summary>
/// HTTP-политика канала обновлений: GET с ручной обработкой redirect-ов, когда каждый hop
/// проверяется по HTTPS/allowlist до выполнения следующего запроса. Требует, чтобы HttpClient
/// не следовал redirect-ам автоматически (AllowAutoRedirect=false).
/// </summary>
internal static class UpdateHttpPolicy
{
    private const int MaxRedirects = 5;

    internal static async Task<HttpResponseMessage?> GetWithValidatedRedirectsAsync(
        HttpClient httpClient,
        Uri initialUri,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(initialUri);

        var currentUri = initialUri;
        for (var redirectCount = 0; redirectCount <= MaxRedirects; redirectCount++)
        {
            if (!UpdateLimits.IsAllowedFinalUri(currentUri))
            {
                return null;
            }

            using var request = new HttpRequestMessage(HttpMethod.Get, currentUri);
            var response = await httpClient
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);
            if (!IsRedirect(response.StatusCode))
            {
                return response;
            }

            var location = response.Headers.Location;
            response.Dispose();
            if (location is null)
            {
                return null;
            }

            var nextUri = location.IsAbsoluteUri ? location : new Uri(currentUri, location);
            if (!UpdateLimits.IsAllowedFinalUri(nextUri))
            {
                return null;
            }

            currentUri = nextUri;
        }

        return null;
    }

    private static bool IsRedirect(HttpStatusCode statusCode) =>
        statusCode is HttpStatusCode.MovedPermanently
            or HttpStatusCode.Found
            or HttpStatusCode.SeeOther
            or HttpStatusCode.TemporaryRedirect
            or HttpStatusCode.PermanentRedirect;
}
