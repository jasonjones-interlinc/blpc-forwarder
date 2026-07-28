using System;

namespace SurePay.BarbadosLightAndPower.Forwarder.service
{
    /// <summary>
    /// Raised when POST /payment fails - either a transport failure or a non-202 response.
    /// StatusCode/ErrorCode are populated when the failure came from the BLPC API itself
    /// (as opposed to a network error), letting callers branch on 400 vs 422 vs 500, etc.
    /// </summary>
    public class PaymentApiException : Exception
    {
        /// <summary>HTTP status code returned by BLPC, if the request reached the server.</summary>
        public int? StatusCode { get; }

        /// <summary>The "code" field from BLPC's {code, message} error body, if present.</summary>
        public string ErrorCode { get; }

        public PaymentApiException( string message, int? statusCode = null, string errorCode = null, Exception innerException = null )
            : base(message, innerException)
        {
            StatusCode = statusCode;
            ErrorCode = errorCode;
        }
    }
}