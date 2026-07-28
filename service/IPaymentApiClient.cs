using SurePay.BarbadosLightAndPower.Forwarder.service.model;
using System.Threading;
using System.Threading.Tasks;

namespace SurePay.BarbadosLightAndPower.Forwarder.service
{
    public interface IPaymentApiClient
    {
        /// <summary>
        /// Submits a real-time payment to BLPC. Completes successfully only on HTTP 202;
        /// any other outcome throws <see cref="PaymentApiException"/>.
        /// </summary>
        Task SubmitPaymentAsync( PaymentRequest payment, CancellationToken cancellationToken = default(CancellationToken) );
    }
}