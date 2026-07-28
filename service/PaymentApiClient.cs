using Newtonsoft.Json;
using SurePay.BarbadosLightAndPower.Forwarder.security;
using SurePay.BarbadosLightAndPower.Forwarder.service.model;
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace SurePay.BarbadosLightAndPower.Forwarder.service
{
    /// <summary>
    /// Client for BLPC's Real-Time Payments Interface: POST {baseUrl}/payment.
    ///
    /// - Attaches the OAuth2 bearer token and the required X-Request-TS header.
    /// - Validates the request via DataAnnotations before sending anything over the wire.
    /// - Retries transient failures (timeouts, 5xx, a single 401) with backoff; 400/422
    ///   are not retried since they indicate the request itself needs to change.
    /// - Parses BLPC's {code, message} error body into <see cref="PaymentApiException"/>.
    /// </summary>
    public class PaymentApiClient : IPaymentApiClient, IDisposable
    {
        private const int MaxTransientRetries = 2;

        private readonly Uri _paymentEndpoint;
        private readonly OAuthClient _oauthClient;
        private readonly HttpClient _httpClient;
        private readonly bool _ownsHttpClient;

        /// <param name="baseUrl">
        /// API base URL, e.g. "https://api.blpc.com.bb/api" (production, per the API form).
        /// "/payment" is appended automatically.
        /// </param>
        /// <param name="oauthClient">Configured OAuth client used to obtain bearer tokens.</param>
        /// <param name="httpClient">
        /// Optional shared HttpClient (recommended: reuse one instance app-wide to avoid
        /// socket exhaustion under .NET Framework). If omitted, one is created and owned here.
        /// </param>
        public PaymentApiClient( string baseUrl, OAuthClient oauthClient, HttpClient httpClient = null )
        {
            if (string.IsNullOrWhiteSpace(baseUrl)) throw new ArgumentException("baseUrl is required", nameof(baseUrl));

            _oauthClient = oauthClient ?? throw new ArgumentNullException(nameof(oauthClient));
            _paymentEndpoint = new Uri(baseUrl.TrimEnd('/') + "/payment");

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

        public async Task SubmitPaymentAsync( PaymentRequest payment, CancellationToken cancellationToken = default(CancellationToken) )
        {
            if (payment == null) throw new ArgumentNullException(nameof(payment));
            ValidatePayment(payment);

            var json = JsonConvert.SerializeObject(payment);

            var attempt = 0;
            while (true)
            {
                attempt++;
                // On a retry, force a fresh token in case the previous attempt failed
                // because the resource server considered the cached token expired.
                var token = await _oauthClient.GetAccessTokenAsync(forceRefresh: attempt > 1, cancellationToken: cancellationToken)
                    .ConfigureAwait(false);

                using (var request = new HttpRequestMessage(HttpMethod.Post, _paymentEndpoint))
                {
                    request.Content = new StringContent(json, Encoding.UTF8, "application/json");
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                    request.Headers.Add("X-Request-TS", DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString());

                    HttpResponseMessage response;
                    try
                    {
                        response = await _httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
                    }
                    catch (HttpRequestException ex)
                    {
                        if (attempt <= MaxTransientRetries)
                        {
                            await DelayBeforeRetry(attempt, cancellationToken).ConfigureAwait(false);
                            continue;
                        }
                        throw new PaymentApiException("Failed to reach the BLPC payment API.", innerException: ex);
                    }
                    catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
                    {
                        if (attempt <= MaxTransientRetries)
                        {
                            await DelayBeforeRetry(attempt, cancellationToken).ConfigureAwait(false);
                            continue;
                        }
                        throw new PaymentApiException("Timed out calling the BLPC payment API.", innerException: ex);
                    }

                    using (response)
                    {
                        if (response.StatusCode == HttpStatusCode.Accepted)
                            return; // 202 - payment accepted for processing

                        var body = await response.Content.ReadAsStringAsync().ConfigureAwait(false);

                        var isRetryableAuthFailure = response.StatusCode == HttpStatusCode.Unauthorized;
                        var isRetryableServerError = IsTransientServerError(response.StatusCode);

                        if ((isRetryableAuthFailure || isRetryableServerError) && attempt <= MaxTransientRetries)
                        {
                            await DelayBeforeRetry(attempt, cancellationToken).ConfigureAwait(false);
                            continue;
                        }

                        throw BuildException(response.StatusCode, body);
                    }
                }
            }
        }

        private static bool IsTransientServerError( HttpStatusCode statusCode )
        {
            var code = (int)statusCode;
            return code == 500 || code == 502 || code == 503 || code == 504;
        }

        private static Task DelayBeforeRetry( int attempt, CancellationToken cancellationToken )
        {
            var delay = TimeSpan.FromSeconds(Math.Pow(2, attempt)); // 2s, then 4s
            return Task.Delay(delay, cancellationToken);
        }

        private static PaymentApiException BuildException( HttpStatusCode statusCode, string body )
        {
            ErrorResponse error = null;
            try
            {
                error = JsonConvert.DeserializeObject<ErrorResponse>(body);
            }
            catch (JsonException)
            {
                // Body wasn't the documented {code, message} shape - fall through with the raw body below.
            }

            var message = error != null
                ? $"BLPC payment API returned {(int)statusCode} ({statusCode}): [{error.Code}] {error.Message}"
                : $"BLPC payment API returned {(int)statusCode} ({statusCode}). Response: {body}";

            return new PaymentApiException(message, (int)statusCode, error?.Code);
        }

        private static void ValidatePayment( PaymentRequest payment )
        {
            var results = new List<ValidationResult>();
            var context = new ValidationContext(payment);
            if (!Validator.TryValidateObject(payment, context, results, validateAllProperties: true))
                throw AggregateValidationError(results);

            if (payment.Payments == null || payment.Payments.Count == 0)
                throw new ValidationException("At least one payment is required.");

            foreach (var accountPayment in payment.Payments)
            {
                var apResults = new List<ValidationResult>();
                var apContext = new ValidationContext(accountPayment);
                if (!Validator.TryValidateObject(accountPayment, apContext, apResults, validateAllProperties: true))
                    throw AggregateValidationError(apResults);
            }
        }

        private static ValidationException AggregateValidationError( List<ValidationResult> results )
        {
            var messages = string.Join("; ", results.Select(r => r.ErrorMessage));
            return new ValidationException($"Payment request failed validation: {messages}");
        }

        public void Dispose()
        {
            if (_ownsHttpClient)
                _httpClient?.Dispose();
        }
    }
}