using Newtonsoft.Json;
using System;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SurePay.BarbadosLightAndPower.Forwarder.security
{
    /// <summary>
    /// OAuth2 "client credentials" token client for the BLPC RTP API.
    ///
    /// - Caches the access token and only requests a new one once it is close to
    ///   expiring (BLPC issues 30-minute tokens; see the API form's Authorization section).
    /// - Thread-safe: concurrent callers share a single in-flight token request instead
    ///   of each firing their own call to the authorization server.
    /// - Supports a forced refresh, so a caller that gets a 401 from the resource API
    ///   can discard a token that the server considers expired/revoked and retry.
    /// </summary>
    public class OAuthClient : IDisposable
    {
        // Refresh a little early to absorb clock skew and the time it takes the
        // token to travel to the resource server.
        private static readonly TimeSpan ExpiryBuffer = TimeSpan.FromSeconds(60);
        private static readonly TimeSpan FallbackLifetime = TimeSpan.FromMinutes(30); // per API form, if expires_in is missing/invalid

        private readonly string _tokenUrl;
        private readonly string _clientId;
        private readonly string _clientSecret;
        private readonly string _scope;
        private readonly HttpClient _httpClient;
        private readonly bool _ownsHttpClient;
        private readonly SemaphoreSlim _tokenLock = new SemaphoreSlim(1, 1);

        private string _accessToken;
        private DateTime _expiresAtUtc = DateTime.MinValue;

        /// <param name="tokenUrl">BLPC authorization server token endpoint.</param>
        /// <param name="clientId">Issued client id.</param>
        /// <param name="clientSecret">Issued client secret.</param>
        /// <param name="scope">
        /// Optional scope string. The API form states the client must request only the
        /// scope(s) matching its use case - pass the scope BLPC assigns for /payment.
        /// </param>
        /// <param name="httpClient">
        /// Optional shared HttpClient. Pass in the same instance your app already uses
        /// elsewhere to avoid socket exhaustion; if omitted, this class creates and owns one.
        /// </param>
        public OAuthClient( string tokenUrl, string clientId, string clientSecret, string scope = null, HttpClient httpClient = null )
        {
            if (string.IsNullOrWhiteSpace(tokenUrl)) throw new ArgumentException("tokenUrl is required", nameof(tokenUrl));
            if (string.IsNullOrWhiteSpace(clientId)) throw new ArgumentException("clientId is required", nameof(clientId));
            if (string.IsNullOrWhiteSpace(clientSecret)) throw new ArgumentException("clientSecret is required", nameof(clientSecret));

            _tokenUrl = tokenUrl;
            _clientId = clientId;
            _clientSecret = clientSecret;
            _scope = scope;

            if (httpClient != null)
            {
                _httpClient = httpClient;
                _ownsHttpClient = false;
            }
            else
            {
                _httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
                _ownsHttpClient = true;
            }
        }

        /// <summary>Returns a cached, valid access token, requesting a new one if needed.</summary>
        public Task<string> GetAccessTokenAsync( CancellationToken cancellationToken = default(CancellationToken) )
        {
            return GetAccessTokenAsync(forceRefresh: false, cancellationToken: cancellationToken);
        }

        /// <summary>
        /// Returns a cached, valid access token, or requests a new one.
        /// Pass <paramref name="forceRefresh"/>=true after receiving a 401 from a
        /// downstream API to discard a token BLPC no longer considers valid.
        /// Safe to call concurrently - only one token request is in flight at a time.
        /// </summary>
        public async Task<string> GetAccessTokenAsync( bool forceRefresh, CancellationToken cancellationToken = default(CancellationToken) )
        {
            if (!forceRefresh && IsTokenValid())
                return _accessToken;

            await _tokenLock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                // Another thread may have already refreshed the token while we waited.
                if (!forceRefresh && IsTokenValid())
                    return _accessToken;

                await RequestNewTokenAsync(cancellationToken).ConfigureAwait(false);
                return _accessToken;
            }
            finally
            {
                _tokenLock.Release();
            }
        }

        private bool IsTokenValid()
        {
            return !string.IsNullOrEmpty(_accessToken) && DateTime.UtcNow < _expiresAtUtc;
        }

        private async Task RequestNewTokenAsync( CancellationToken cancellationToken )
        {
            var form = new StringBuilder();
            form.Append("grant_type=client_credentials");
            form.Append("&client_id=").Append(Uri.EscapeDataString(_clientId));
            form.Append("&client_secret=").Append(Uri.EscapeDataString(_clientSecret));
            if (!string.IsNullOrEmpty(_scope))
                form.Append("&scope=").Append(Uri.EscapeDataString(_scope));

            using (var content = new StringContent(form.ToString(), Encoding.UTF8, "application/x-www-form-urlencoded"))
            using (var request = new HttpRequestMessage(HttpMethod.Post, _tokenUrl) { Content = content })
            {
                HttpResponseMessage response;
                try
                {
                    response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
                }
                catch (HttpRequestException ex)
                {
                    throw new OAuthTokenException("Failed to reach the BLPC authorization server.", ex);
                }
                catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
                {
                    throw new OAuthTokenException("Timed out while requesting an access token from BLPC.", ex);
                }

                using (response)
                {
                    var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);

                    if (!response.IsSuccessStatusCode)
                    {
                        throw new OAuthTokenException(
                            $"Token request failed with status {(int)response.StatusCode} ({response.StatusCode}). Response: {body}");
                    }

                    TokenResponse token;
                    try
                    {
                        token = JsonConvert.DeserializeObject<TokenResponse>(body);
                    }
                    catch (JsonException ex)
                    {
                        throw new OAuthTokenException("Could not parse the token response from BLPC.", ex);
                    }

                    if (token == null || string.IsNullOrEmpty(token.AccessToken))
                        throw new OAuthTokenException("Token response did not contain an access_token.");

                    _accessToken = token.AccessToken;

                    var lifetime = token.ExpiresIn > 0 ? TimeSpan.FromSeconds(token.ExpiresIn) : FallbackLifetime;
                    var effectiveLifetime = lifetime > ExpiryBuffer ? lifetime - ExpiryBuffer : lifetime;

                    _expiresAtUtc = DateTime.UtcNow.Add(effectiveLifetime);
                }
            }
        }

        public void Dispose()
        {
            _tokenLock.Dispose();
            if (_ownsHttpClient)
                _httpClient?.Dispose();
        }
    }
}