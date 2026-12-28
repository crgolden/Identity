namespace Identity.CAPTCHA;

using System.Net.Http;
using System.Net.Http.Json;
using Microsoft.Extensions.Options;

public sealed class ReCAPTCHAService : ICAPTCHAService
{
    internal const string SiteverifySuccessFieldName = "success";

    internal const string SiteverifyScoreFieldName = "score";

    internal const string SiteverifySecretFieldName = "secret";

    internal const string SiteverifyTokenFieldName = "response";

    private readonly HttpClient _httpClient;
    private readonly ReCAPTCHAOptions _options;

    public ReCAPTCHAService(HttpClient httpClient, IOptions<ReCAPTCHAOptions> options)
    {
        _httpClient = httpClient;
        _options = options.Value;
    }

    public string? SiteKey => _options.SiteKey;

    public Uri? ScriptEndpoint => _options.ScriptEndpoint;

    public async Task<CAPTCHAVerdict> VerifyAsync(string? token, CancellationToken cancellationToken = default)
    {
        var score = await GetScoreAsync(token, cancellationToken);
        return new CAPTCHAVerdict(score >= _options.ScoreThreshold, score);
    }

    private async Task<decimal> GetScoreAsync(string? token, CancellationToken cancellationToken)
    {
        if (IsNullOrWhiteSpace(token) || IsNullOrWhiteSpace(_options.SecretKey))
        {
            return decimal.Zero;
        }

        var content = new FormUrlEncodedContent(
        [
            new KeyValuePair<string, string>(SiteverifySecretFieldName, _options.SecretKey),
            new KeyValuePair<string, string>(SiteverifyTokenFieldName, token)
        ]);

        var response = await _httpClient.PostAsync(_options.VerifyEndpoint, content, cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            return decimal.Zero;
        }

        var result = await response.Content.ReadFromJsonAsync<RecaptchaResponse>(cancellationToken);
        if (result is null || !result.Success)
        {
            return decimal.Zero;
        }

        return result.Score;
    }
}
