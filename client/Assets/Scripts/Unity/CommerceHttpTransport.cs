using System.Text;
using System.Threading.Tasks;
using Qqtang.Core.Commerce;
using UnityEngine.Networking;

namespace Qqtang.UnityClient
{
    /// <summary>
    /// Commerce HTTP over UnityWebRequest: the one HTTP stack that also works in WebGL mini-games, where there
    /// are no sockets. It completes on the main thread, so the callers' continuations stay there too.
    /// </summary>
    public sealed class CommerceHttpTransport : ICommerceTransport
    {
        private const int TimeoutSeconds = 10;

        public Task<CommerceHttpResult> SendAsync(string method, string url, string jsonBody, string bearerToken)
        {
            var done = new TaskCompletionSource<CommerceHttpResult>();
            var request = new UnityWebRequest(url, method) { downloadHandler = new DownloadHandlerBuffer(), timeout = TimeoutSeconds };
            if (jsonBody != null)
            {
                request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(jsonBody));
                request.SetRequestHeader("Content-Type", "application/json");
            }
            if (!string.IsNullOrEmpty(bearerToken)) request.SetRequestHeader("Authorization", "Bearer " + bearerToken);
            request.SendWebRequest().completed += _ =>
            {
                // Only a complete HTTP answer counts. Offline, DNS failure, timeout or a body cut short all report
                // status 0, so the caller never reads half an answer as a whole one.
                bool answered = request.result == UnityWebRequest.Result.Success || request.result == UnityWebRequest.Result.ProtocolError;
                var result = answered
                    ? new CommerceHttpResult { Status = (int)request.responseCode, Body = request.downloadHandler.text }
                    : new CommerceHttpResult();
                request.Dispose();
                done.SetResult(result);
            };
            return done.Task;
        }
    }
}
