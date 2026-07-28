using Newtonsoft.Json;

namespace SurePay.BarbadosLightAndPower.Forwarder.security
{
    /// <summary>
    /// Strongly-typed shape of BLPC's OAuth2 client-credentials token response.
    /// Replaces the use of `dynamic` so a malformed/changed response fails fast
    /// and predictably instead of throwing a RuntimeBinderException deep in a call stack.
    /// </summary>
    internal class TokenResponse
    {
        [JsonProperty("access_token")]
        public string AccessToken { get; set; }

        [JsonProperty("token_type")]
        public string TokenType { get; set; }

        [JsonProperty("expires_in")]
        public int ExpiresIn { get; set; }

        [JsonProperty("scope")]
        public string Scope { get; set; }
    }
}