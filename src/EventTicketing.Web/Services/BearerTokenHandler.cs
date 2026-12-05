using System.Net.Http.Headers;

namespace EventTicketing.Web.Services;

/// <summary>Adds "Authorization: Bearer &lt;jwt&gt;" to every API request made for a signed-in user.</summary>
public class BearerTokenHandler(IHttpContextAccessor httpContextAccessor, JwtTokenService tokens)
    : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var user = httpContextAccessor.HttpContext?.User;
        if (user?.Identity?.IsAuthenticated == true)
        {
            request.Headers.Authorization =
                new AuthenticationHeaderValue("Bearer", tokens.CreateToken(user));
        }

        return base.SendAsync(request, cancellationToken);
    }
}
