using Newtonsoft.Json;

namespace SurePay.BarbadosLightAndPower.Forwarder.service.model
{
    /// <summary>
    /// Matches the {code, message} JSON body BLPC returns for 400/422/500 responses.
    /// </summary>
    public class ErrorResponse
    {
        [JsonProperty("code")]
        public string Code { get; set; }

        [JsonProperty("message")]
        public string Message { get; set; }
    }
}