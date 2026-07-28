using Newtonsoft.Json;
using System.ComponentModel.DataAnnotations;

namespace SurePay.BarbadosLightAndPower.Forwarder.service.model
{
    public class AccountPayment
    {
        [Required]
        [JsonProperty("accountId")]
        public string AccountId { get; set; }

        [Range(typeof(decimal), "0.01", "999999999999")]
        [JsonProperty("paymentAmount")]
        public decimal PaymentAmount { get; set; }
    }
}