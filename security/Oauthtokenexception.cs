using System;

namespace SurePay.BarbadosLightAndPower.Forwarder.security
{
    /// <summary>
    /// Raised when an access token cannot be obtained from BLPC's authorization server
    /// (network failure, non-success status, or an unparsable/incomplete response).
    /// </summary>
    public class OAuthTokenException : Exception
    {
        public OAuthTokenException( string message ) : base(message) { }

        public OAuthTokenException( string message, Exception innerException ) : base(message, innerException) { }
    }
}