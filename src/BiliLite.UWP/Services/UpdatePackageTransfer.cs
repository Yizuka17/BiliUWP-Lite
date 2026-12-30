using BiliLite.Models.Responses;
using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace BiliLite.Services
{
    internal static class UpdatePackageTransfer
    {
        private static async Task<HttpResponseMessage> OpenDownloadAsync(HttpClient client, Uri uri, CancellationToken token)
        {
            for (var redirect = 0; redirect <= 4; redirect++)
            {
                if (uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort || uri.UserInfo.Length != 0 ||
                    (uri.Host != "github.com" && uri.Host != "release-assets.githubusercontent.com" &&
                     uri.Host != "objects.githubusercontent.com" && uri.Host != "github-releases.githubusercontent.com"))
                    throw new InvalidDataException("安装包的下载地址不受支持。");
                var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
                if (response.StatusCode == System.Net.HttpStatusCode.OK) return response;
                using (response)
                {
                    var location = response.Headers.Location;
                    if (location == null || (int)response.StatusCode < 300 || (int)response.StatusCode >= 400)
                        throw new HttpRequestException($"GitHub 返回 HTTP {(int)response.StatusCode}");
                    uri = new Uri(uri, location);
                }
            }
            throw new HttpRequestException("下载重定向次数过多。");
        }

        public static async Task DownloadAsync(HttpClient client, UpdateAsset asset, Stream file,
            IProgress<long> progress, CancellationToken cancellation)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            timeout.CancelAfter(TimeSpan.FromSeconds(60));
            var token = timeout.Token;
            using var response = await OpenDownloadAsync(client, new Uri(asset.Url), token).ConfigureAwait(false);
            using var registration = token.Register(response.Dispose);
            if (response.Content.Headers.ContentLength is long length && length != asset.Size)
                throw new InvalidDataException("服务器返回的安装包大小不符。");
            using var input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
            var buffer = new byte[81920];
            var watch = Stopwatch.StartNew();
            long received = 0;
            while (true)
            {
                var count = await input.ReadAsync(buffer, 0, buffer.Length, token).ConfigureAwait(false);
                if (count == 0) break;
                timeout.CancelAfter(TimeSpan.FromSeconds(60));
                received += count;
                if (received > asset.Size) throw new InvalidDataException("下载内容超过安装包大小。");
                await file.WriteAsync(buffer, 0, count, token).ConfigureAwait(false);
                if (watch.ElapsedMilliseconds < 100) continue;
                progress.Report(received);
                watch.Restart();
            }
            if (received != asset.Size) throw new InvalidDataException("下载未完成。");
            progress.Report(received);
            token.ThrowIfCancellationRequested();
        }
    }
}
