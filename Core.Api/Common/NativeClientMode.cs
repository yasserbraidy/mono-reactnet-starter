using Microsoft.Net.Http.Headers;

namespace Core.Api.Common;

/// <summary>
/// Native login mode: a request with the header <c>X-Client: native</c> gets its refresh token in the response body
/// (and no cookie), and sends it back in the request body. It exists for the mobile app, which has no cookie jar.
///
/// A browser must never get it, so the mode is on only when the request carries NO <c>Origin</c> header. A browser
/// always sends <c>Origin</c> on a POST (cross-origin or same-origin) and page script cannot remove or change it, so
/// even if a web page sent <c>X-Client: native</c> it would be treated as an ordinary web request (cookie, no token
/// in the body). The CORS policy is deliberately not relied on: it allows any header from the allowed origins.
/// </summary>
public static class NativeClientMode
{
    /// <summary>The request header that asks for native mode.</summary>
    public const string HeaderName = "X-Client";

    /// <summary>The only header value that asks for native mode.</summary>
    public const string NativeValue = "native";

    /// <summary>True when native mode applies to this request (see the class remarks).</summary>
    public static bool IsRequested(HttpRequest request)
    {
        if (request.Headers.ContainsKey(HeaderNames.Origin))
            return false;

        return request.Headers.TryGetValue(HeaderName, out var values)
            && values.Count == 1
            && string.Equals(values[0], NativeValue, StringComparison.OrdinalIgnoreCase);
    }
}
