using Illuminat.Utilities.Logging;
using MTITL.AML.Contracts;
using PBSTL.Forwarder.Adaptor;
using SurePay.BarbadosLightAndPower.Forwarder.security;
using SurePay.BarbadosLightAndPower.Forwarder.service;
using SurePay.BarbadosLightAndPower.Forwarder.service.model;
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Net.Http;

namespace SurePay.BarbadosLightAndPower.Forwarder
{
    internal class BlpcForwardingAdapter : ADTForwardingAdaptor
    {
        protected static readonly Logger s_logger = new Logger(nameof(BlpcForwardingAdapter));

        // --- Shared singletons -------------------------------------------------
        // Created once and reused for the process lifetime: HttpClient is designed
        // to be reused, and OAuthClient caches/refreshes its own token internally,
        // so there is no benefit (and real cost - socket exhaustion, redundant
        // token requests) to building these per-request.

        private static readonly object s_initLock = new object();
        private static HttpClient s_httpClient;
        private static OAuthClient s_oauthClient;
        private static PaymentApiClient s_paymentClient;

        static BlpcForwardingAdapter()
        {
            // BLPC requires TLS 1.2+; ensure it's enabled regardless of OS/registry defaults.
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        }

        private static PaymentApiClient PaymentClient
        {
            get
            {
                if (s_paymentClient != null)
                    return s_paymentClient;

                lock (s_initLock)
                {
                    if (s_paymentClient != null)
                        return s_paymentClient;

                    s_httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };

                    s_oauthClient = new OAuthClient(
                        tokenUrl: ConfigurationManager.AppSettings["Blpc:TokenUrl"],
                        clientId: ConfigurationManager.AppSettings["Blpc:ClientId"],
                        clientSecret: ConfigurationManager.AppSettings["Blpc:ClientSecret"],
                        scope: ConfigurationManager.AppSettings["Blpc:Scope"],
                        httpClient: s_httpClient);

                    s_paymentClient = new PaymentApiClient(
                        baseUrl: ConfigurationManager.AppSettings["Blpc:BaseUrl"],
                        oauthClient: s_oauthClient,
                        httpClient: s_httpClient);

                    return s_paymentClient;
                }
            }
        }

        // --- ADTForwardingAdaptor ------------------------------------------------

        protected override void ForwardCore( ForwardingPayload request )
        {
            s_logger.Enter(this, nameof(ForwardCore), null);

            var forwardingRequest = request.Request;
            if (forwardingRequest == null)
            {
                request.RecordFailureNoReTry("ForwardingPayload.Request was null; nothing to forward to BLPC.");
                return;
            }

            PaymentRequest paymentRequest;
            try
            {
                paymentRequest = BuildPaymentRequest(forwardingRequest);
            }
            catch (Exception ex)
            {
                // Malformed/incomplete local data - retrying without a fix won't help.
                request.RecordFailureNoReTry($"Could not build BLPC payment request: {ex.Message}");
                return;
            }

            try
            {
                PaymentClient.SubmitPaymentAsync(paymentRequest).GetAwaiter().GetResult();
                // No exception => HTTP 202 from BLPC; request.IsSuccess is true by default.
            }
            catch (ValidationException ex)
            {
                // Failed local validation before anything was sent to BLPC.
                request.RecordFailureNoReTry($"BLPC payment request failed validation: {ex.Message}");
            }
            catch (PaymentApiException ex) when (ex.StatusCode == 400 || ex.StatusCode == 422)
            {
                // BLPC rejected the payload itself (bad request / validation failure).
                // Resending the same data will fail again.
                request.RecordFailureNoReTry($"BLPC rejected the payment: {ex.Message}");
            }
            catch (PaymentApiException ex)
            {
                // 500 from BLPC (after internal retries were exhausted) or a transport failure.
                // Worth retrying later.
                request.RecordFailure($"BLPC payment submission failed: {ex.Message}");
            }
            catch (OAuthTokenException ex)
            {
                // Couldn't get a token at all - could be transient (network/auth server down).
                request.RecordFailure($"Could not authenticate with BLPC: {ex.Message}");
            }
        }

        private static PaymentRequest BuildPaymentRequest( ForwardingRequest forwardingRequest )
        {
            if (string.IsNullOrWhiteSpace(forwardingRequest.AmlTransactionId))
                throw new ArgumentException("AmlTransactionId is required to submit a BLPC payment.");

            if (string.IsNullOrWhiteSpace(forwardingRequest.AccountId))
                throw new ArgumentException("AccountId is required to submit a BLPC payment.");

            if (!forwardingRequest.PaymentAmt.HasValue)
                throw new ArgumentException("PaymentAmt is required to submit a BLPC payment.");

            var paymentDateTime = forwardingRequest.CreDttm.HasValue
                ? new DateTimeOffset(DateTime.SpecifyKind(forwardingRequest.CreDttm.Value, DateTimeKind.Local))
                : DateTimeOffset.Now;

            return new PaymentRequest
            {
                TransactionId = forwardingRequest.AmlTransactionId,
                PaymentDateTime = paymentDateTime,

                // PLACEHOLDER: ForwardingRequest has no field that clearly represents the
                // paying customer's name. Using a fixed placeholder until confirmed - replace
                // this with the correct source (or a configured value) before go-live.
                Payee = "UNKNOWN PAYEE",

                Payments = new List<AccountPayment>
                {
                    new AccountPayment
                    {
                        AccountId = forwardingRequest.AccountId,
                        PaymentAmount = forwardingRequest.PaymentAmt.Value
                    }
                }
            };
        }
    }
}