using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Relativity.Transfer.SDK.Interfaces.Authentication;

namespace MyCompany.MyApp.TransferTool.Authentication
{
    /// <summary>
    /// Supplies the Transfer SDK with an OAuth2 bearer token from the Client Credentials flow.
    /// The SDK calls <see cref="GetCredentialsAsync"/> whenever it needs a token, including again
    /// during long transfers, so this class hands out a cached token and fetches a new one shortly
    /// before the current one expires. It never uses a username and password.
    /// </summary>
    public sealed class ClientCredentialsAuthenticationProvider : IRelativityAuthenticationProvider, IDisposable
    {
        private const string TokenPath = "/Relativity/Identity/connect/token";
        private static readonly TimeSpan MaxRefreshMargin = TimeSpan.FromMinutes(5);
        private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(60);

        private readonly string _clientId;
        private readonly string _clientSecret;
        private readonly string _scope;
        private readonly HttpClient _httpClient = new HttpClient { Timeout = RequestTimeout };
        private readonly SemaphoreSlim _lock = new SemaphoreSlim(1, 1);

        private string _accessToken;
        private DateTimeOffset _refreshAfter = DateTimeOffset.MinValue;

        public ClientCredentialsAuthenticationProvider(Uri instanceUrl, string clientId, string clientSecret, string scope)
        {
            BaseAddress = instanceUrl ?? throw new ArgumentNullException(nameof(instanceUrl));
            _clientId = clientId ?? throw new ArgumentNullException(nameof(clientId));
            _clientSecret = clientSecret ?? throw new ArgumentNullException(nameof(clientSecret));
            _scope = scope ?? throw new ArgumentNullException(nameof(scope));
        }

        /// <summary>The Relativity aiR instance, for example https://contoso.relativity.one.</summary>
        public Uri BaseAddress { get; }

        public async Task<RelativityCredentials> GetCredentialsAsync(CancellationToken cancellationToken)
        {
            // The SDK may ask from several threads at once; only one token request goes out.
            await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                if (_accessToken == null || DateTimeOffset.UtcNow >= _refreshAfter)
                {
                    await RequestTokenAsync(cancellationToken).ConfigureAwait(false);
                }

                return new RelativityCredentials(_accessToken, BaseAddress);
            }
            finally
            {
                _lock.Release();
            }
        }

        private async Task RequestTokenAsync(CancellationToken cancellationToken)
        {
            var form = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "client_credentials",
                ["client_id"] = _clientId,
                ["client_secret"] = _clientSecret,
                ["scope"] = _scope,
            });

            var tokenUrl = new Uri(BaseAddress, TokenPath);
            HttpResponseMessage response;
            try
            {
                response = await _httpClient.PostAsync(tokenUrl, form, cancellationToken).ConfigureAwait(false);
            }
            catch (HttpRequestException ex)
            {
                throw new InvalidOperationException(
                    $"Could not reach {tokenUrl}. Check RELATIVITY_INSTANCE_URL and your network or proxy settings.", ex);
            }
            catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
            {
                // HttpClient reports its own timeout as a TaskCanceledException. Without this, callers
                // would see a cancellation that nobody asked for.
                throw new InvalidOperationException(
                    $"The token request to {tokenUrl} timed out after {RequestTimeout.TotalSeconds:0} seconds. " +
                    "Check your network or proxy settings, then try again.", ex);
            }

            using (response)
            {
                string body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    // The body is an OAuth2 error such as {"error":"invalid_client"}. It never echoes the secret.
                    throw new InvalidOperationException(
                        $"The token request failed ({(int)response.StatusCode}): {body}. " +
                        "invalid_client means the client ID or secret is wrong, or the secret was regenerated: copy it " +
                        "again from the OAuth2 Client tab. invalid_scope means the OAuth2 client cannot request scope '" + _scope + "'.");
                }

                using (JsonDocument json = JsonDocument.Parse(body))
                {
                    JsonElement root = json.RootElement;
                    if (!root.TryGetProperty("access_token", out JsonElement token) || token.ValueKind != JsonValueKind.String)
                    {
                        throw new InvalidOperationException("The token response did not contain an access_token.");
                    }

                    // expires_in is in seconds and follows the OAuth2 client's Access Token Lifetime setting.
                    int expiresIn = root.TryGetProperty("expires_in", out JsonElement exp) && exp.TryGetInt32(out int seconds)
                        ? seconds
                        : 3600;
                    TimeSpan lifetime = TimeSpan.FromSeconds(expiresIn);
                    TimeSpan margin = lifetime.Ticks / 4 < MaxRefreshMargin.Ticks
                        ? TimeSpan.FromTicks(lifetime.Ticks / 4)
                        : MaxRefreshMargin;

                    _accessToken = token.GetString();
                    _refreshAfter = DateTimeOffset.UtcNow + lifetime - margin;
                }
            }
        }

        public void Dispose()
        {
            _httpClient.Dispose();
            _lock.Dispose();
        }
    }
}
