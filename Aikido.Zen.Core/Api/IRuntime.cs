using System;
using System.Collections.Generic;
using System.Net;
using System.Threading;
using System.Threading.Tasks;

namespace Aikido.Zen.Core.Api
{
    internal interface IRuntimeAPIClient
    {
        Task<ConfigLastUpdatedAPIResponse> GetConfigLastUpdated(string token, CancellationToken cancellationToken);
        Task<ReportingAPIResponse> GetConfig(string token, CancellationToken cancellationToken);
        Task<SidequestConfigResponse> GetSidequestConfig(string token, CancellationToken cancellationToken);
        Task<SidequestResponse> GetSidequestResponse(string token, string ipAddress, string userId, string method, string path, CancellationToken cancellationToken);
        Task<SidequestResponse> SubmitSidequestForm(string token, string ipAddress, string continuationId, Dictionary<string, object> bodyFields, CancellationToken cancellationToken);
        Task<HttpStatusCode> SubscribeToConfigUpdates(string token, Func<long, Task> onUpdate, Action<SidequestIpChanges> onIpChanges, CancellationToken cancellationToken);
    }
}
