# BLPC RTP API Client

Files delivered:

```
security/OAuthClient.cs           OAuth2 client-credentials token client (caching, thread-safe, retries)
security/TokenResponse.cs         DTO for the token endpoint's JSON response
security/OAuthTokenException.cs   Thrown on token-acquisition failures
service/PaymentApiClient.cs       POST /payment client (headers, retries, error parsing)
service/IPaymentApiClient.cs      Interface for DI/testing
service/PaymentApiException.cs    Thrown on payment-submission failures
service/PaymentApiException.cs
service/model/PaymentRequest.cs   Request body model
service/model/AccountPayment.cs   Your existing model, unchanged
service/model/ErrorResponse.cs    {code, message} error body model
service/json/IsoDateTimeOffsetConverter.cs   Formats paymentDateTime like the PDF's example
```

## One-time app startup

.NET Framework 4.6.1 does not always negotiate TLS 1.2 by default depending on OS/registry
settings, and the API form requires TLS 1.2+. Set this once, early (e.g. `Application_Start`
or `Main`), and raise the connection limit so a busy forwarder isn't throttled by the
default of 2 concurrent connections per host:

```csharp
System.Net.ServicePointManager.SecurityProtocol = System.Net.SecurityProtocolType.Tls12;
System.Net.ServicePointManager.DefaultConnectionLimit = 20;
```

## Wiring it up

Create **one** `HttpClient`, one `OAuthClient`, and one `PaymentApiClient` for the lifetime
of your app/service (register as singletons if you're using DI) rather than per-request -
`HttpClient` is designed to be reused.

```csharp
var httpClient = new HttpClient(); // shared instance

var oauthClient = new OAuthClient(
    tokenUrl: ConfigurationManager.AppSettings["Blpc:TokenUrl"],      // authorization server URL BLPC issues
    clientId: ConfigurationManager.AppSettings["Blpc:ClientId"],
    clientSecret: ConfigurationManager.AppSettings["Blpc:ClientSecret"],
    scope: ConfigurationManager.AppSettings["Blpc:Scope"],            // only the scope(s) you actually need
    httpClient: httpClient);

var paymentClient = new PaymentApiClient(
    baseUrl: "https://api.blpc.com.bb/api",                          // production base URL from the API form
    oauthClient: oauthClient,
    httpClient: httpClient);
```

Store `clientId`/`clientSecret` in a secrets store (Azure Key Vault, protected config
section, etc.) - never in source control - since the API form requires them to be kept
secure and notes they rotate every 3 months.

## Submitting a payment

```csharp
var request = new PaymentRequest
{
    PaymentDateTime = DateTimeOffset.Now,
    TransactionId = "9549939",
    Payee = "John Doe",
    Payments = new List<AccountPayment>
    {
        new AccountPayment { AccountId = "434550000", PaymentAmount = 123.87m }
    }
};

try
{
    await paymentClient.SubmitPaymentAsync(request);
    // 202 - BLPC accepted the payment for processing.
}
catch (ValidationException ex)
{
    // Request failed local validation before anything was sent - fix the data, don't retry as-is.
}
catch (PaymentApiException ex) when (ex.StatusCode == 400 || ex.StatusCode == 422)
{
    // BLPC rejected the request (ex.ErrorCode / ex.Message carry BLPC's {code, message}).
    // Log and surface to an operator - resending the same payload will fail again.
}
catch (PaymentApiException ex)
{
    // 500 from BLPC after retries were exhausted, or a transport failure. Safe to
    // queue for a later retry - consider your own idempotency around transactionId
    // in case BLPC actually processed it before the error was returned.
}
catch (OAuthTokenException ex)
{
    // Could not obtain a token at all - check credentials/connectivity to the auth server.
}
```

## Notes on the API form itself

- The **worked example** and the **field list** under "Request Body" both use
  `paymentDateTime` / `payee`. A separate "Schema Definitions" section calls the same
  concepts `transactionDateTime` / `paidby` instead - likely a documentation slip. This
  client follows the worked example/field list. If BLPC's actual server rejects those
  field names, that's worth confirming with `isservice@blpc.com.bb` before go-live.
- `X-Request-TS` is sent as an epoch **seconds** timestamp (`DateTimeOffset.UtcNow.ToUnixTimeSeconds()`).
  The form doesn't specify seconds vs. milliseconds explicitly - confirm with BLPC if calls
  are rejected for timestamp format/skew reasons.
- IP whitelisting is required before BLPC will accept traffic at all - make sure your
  outbound IP(s) are registered with BLPC before testing against production.
- A future mTLS requirement is planned for ~Q2 2026 (not yet in this iteration); when that
  lands you'll add a client certificate to the `HttpClientHandler`/`WebRequestHandler` used
  to build `HttpClient` - this code doesn't need to change otherwise.