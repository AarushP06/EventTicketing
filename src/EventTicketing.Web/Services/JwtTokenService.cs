using System.Security.Claims;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace EventTicketing.Web.Services;

/// <summary>
/// Turns the signed-in Identity user into a short-lived JWT for the WebAPI.
/// Claims: "sub" (user id), "email", and one "role" claim per role.
/// The API validates it with the same issuer, audience and signing key.
/// </summary>
public class JwtTokenService(IOptions<JwtOptions> options)
{
    private readonly JwtOptions _options = options.Value;
    private readonly JsonWebTokenHandler _handler = new();

    public string CreateToken(ClaimsPrincipal user)
    {
        if (string.IsNullOrWhiteSpace(_options.SigningKey) || _options.SigningKey.Length < 32)
            throw new InvalidOperationException("Jwt:SigningKey must be set and at least 32 characters.");

        var claims = new List<Claim>
        {
            new("sub", user.FindFirstValue(ClaimTypes.NameIdentifier) ?? ""),
            new("email", user.Identity?.Name ?? "")
        };
        claims.AddRange(user.FindAll(ClaimTypes.Role).Select(r => new Claim("role", r.Value)));

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_options.SigningKey));
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = _options.Issuer,
            Audience = _options.Audience,
            Subject = new ClaimsIdentity(claims),
            Expires = DateTime.UtcNow.AddMinutes(_options.ExpiryMinutes),
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256)
        };

        return _handler.CreateToken(descriptor);
    }
}
