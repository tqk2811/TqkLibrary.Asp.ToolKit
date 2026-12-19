using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace TqkLibrary.Asp.ToolKit.Http.HttpClientHandles
{
    //https://gist.github.com/damianh/038195c1ab0c5013ad3883d7e3c59d99
    /// <summary>
    /// 
    /// </summary>
    public class CookieHandler : DelegatingHandler
    {
        /// <summary>
        ///
        /// </summary>
        public CookieContainer CookieContainer { get; }

        /// <summary>
        ///
        /// </summary>
        public event EventHandler<CookieContainer>? CookieChanged;

        /// <summary>
        /// 
        /// </summary>
        public CookieHandler(HttpMessageHandler innerHandler) : base(innerHandler ?? throw new ArgumentNullException(nameof(innerHandler)))
        {
            this.CookieContainer = new CookieContainer();
        }

        /// <summary>
        /// 
        /// </summary>
        /// <exception cref="ArgumentNullException"></exception>
        public CookieHandler(CookieContainer cookieContainer, HttpMessageHandler innerHandler) : base(innerHandler ?? throw new ArgumentNullException(nameof(innerHandler)))
        {
            this.CookieContainer = cookieContainer ?? throw new ArgumentNullException(nameof(cookieContainer));
        }

        /// <summary>
        /// 
        /// </summary>
        /// <param name="request"></param>
        /// <param name="cancellationToken"></param>
        /// <returns></returns>
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken = default)
        {
            string cookie = CookieContainer.GetCookieHeader(request.RequestUri ?? throw new InvalidOperationException("Request has no RequestUri."));
            if (!string.IsNullOrEmpty(cookie)) request.Headers.Add("Cookie", cookie);

            var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);

            if (response.Headers.TryGetValues("Set-Cookie", out var newCookies))
            {
                // The inner handler may have followed redirects: cookies belong to the final URI, not the original one
                Uri cookieUri = response.RequestMessage?.RequestUri ?? request.RequestUri!;
                // CookieContainer is thread-safe so no lock is needed; the old lock also leaked the response when cancelled while waiting
                foreach (var cookieHeader in newCookies)
                {
                    try
                    {
                        // CookieContainer.SetCookies (the .NET RFC 6265 parser) instead of parsing
                        // SetCookieHeaderValue by hand: avoids edge cases that differ from the default
                        // SocketsHttpHandler behavior with UseCookies=true.
                        CookieContainer.SetCookies(cookieUri, cookieHeader);
                    }
                    catch (CookieException)
                    {
                        // malformed cookie: ignore (matches browser behaviour)
                    }
                }

                ThreadPool.QueueUserWorkItem(_ => CookieChanged?.Invoke(this, CookieContainer));
            }

            return response;
        }
    }
}
