using System.Net;
using Yarp.ReverseProxy.Transforms;

namespace ApiGateway;

internal static class CreatedLocationTransform
{
    internal static ValueTask Apply(ResponseTransformContext context)
    {
        if (context.ProxyResponse is not { StatusCode: HttpStatusCode.Created, Headers.Location: { } location } response)
        {
            return ValueTask.CompletedTask;
        }

        var path = location.OriginalString;
        if (location.IsAbsoluteUri && response.RequestMessage?.RequestUri is { } requestUri &&
            Uri.Compare(
                location,
                requestUri,
                UriComponents.SchemeAndServer,
                UriFormat.SafeUnescaped,
                StringComparison.OrdinalIgnoreCase) == 0)
        {
            path = location.PathAndQuery + location.Fragment;
        }

        if (path.StartsWith('/') && !path.StartsWith("//", StringComparison.Ordinal) &&
            !path.Equals("/api", StringComparison.OrdinalIgnoreCase) &&
            !path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase))
        {
            context.HttpContext.Response.Headers.Location = $"/api{path}";
        }

        return ValueTask.CompletedTask;
    }
}
