namespace EventTicketing.Web.Services;

public class ApiOptions
{
    public const string SectionName = "Api";

    /// <summary>Base URL of the WebAPI, ending with a slash.</summary>
    public string BaseUrl { get; set; } = "https://localhost:7201/";

    /// <summary>When true, use the in-memory FakeEventApiClient instead of calling the real API.</summary>
    public bool UseFakeApi { get; set; }
}

public class JwtOptions
{
    public const string SectionName = "Jwt";

    public string Issuer { get; set; } = "EventTicketing.Web";
    public string Audience { get; set; } = "EventTicketing.Api";

    /// <summary>Shared with the API. Keep it in user secrets locally and Key Vault in Azure.</summary>
    public string SigningKey { get; set; } = "";

    public int ExpiryMinutes { get; set; } = 30;
}
