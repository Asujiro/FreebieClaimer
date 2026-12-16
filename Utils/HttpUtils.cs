using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;

namespace FreebieClaimer.Utils
{
    internal class HttpUtils
    {
        private const string DefaultUserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36";

        public static readonly HttpClient Client = CreateClient();
        public static readonly HttpClient NoRedirectClient = CreateNoRedirectClient();

        private static HttpClient CreateClient()
        {
            var client = new HttpClient();
            client.DefaultRequestHeaders.UserAgent.ParseAdd(DefaultUserAgent);
            return client;
        }

        private static HttpClient CreateNoRedirectClient()
        {
            var handler = new HttpClientHandler
            {
                AllowAutoRedirect = false
            };
            var client = new HttpClient(handler)
            {
                Timeout = TimeSpan.FromSeconds(10)
            };
            client.DefaultRequestHeaders.UserAgent.ParseAdd(DefaultUserAgent);
            return client;
        }
    }
}
