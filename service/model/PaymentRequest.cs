using Newtonsoft.Json;
using SurePay.BarbadosLightAndPower.Forwarder.service.json;
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace SurePay.BarbadosLightAndPower.Forwarder.service.model
{
    /// <summary>
    /// Body for POST /payment, per the BLPC RTP API form's request example:
    /// {
    ///   "paymentDateTime": "2025-06-07T12:01:00-04:00",
    ///   "transactionId": "9549939",
    ///   "payee": "John Doe",
    ///   "payments": [ { "accountId": "434550000", "paymentAmount": 123.87 } ]
    /// }
    ///
    /// Note: the API form's separate "Transaction" schema section names the same fields
    /// transactionDateTime/paidby instead of paymentDateTime/payee. The worked example and
    /// the "Request Body" field list agree on paymentDateTime/payee, so this class follows
    /// that - confirm with BLPC/isservice@blpc.com.bb if you see the API reject these names.
    /// </summary>
    public class PaymentRequest
    {
        [Required]
        [JsonProperty("paymentDateTime")]
        [JsonConverter(typeof(IsoDateTimeOffsetConverter))]
        public DateTimeOffset PaymentDateTime { get; set; }

        [Required(AllowEmptyStrings = false)]
        [JsonProperty("transactionId")]
        public string TransactionId { get; set; }

        [Required(AllowEmptyStrings = false)]
        [JsonProperty("payee")]
        public string Payee { get; set; }

        [Required]
        [MinLength(1, ErrorMessage = "At least one payment is required.")]
        [JsonProperty("payments")]
        public List<AccountPayment> Payments { get; set; } = new List<AccountPayment>();
    }
}