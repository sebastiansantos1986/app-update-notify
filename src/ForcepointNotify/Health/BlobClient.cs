using System.Net.Http;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Xml.Linq;

namespace ForcepointNotify.Health;

/// <summary>
/// The three blob storage calls the check needs (Azure Storage REST, no SDK): list a folder, download a file, and add a
/// log file. The SAS token is appended to each request and never written to the log: errors show only the status.
/// </summary>
public sealed class BlobClient : IDisposable
{
    private const string ApiVersion = "2023-11-03";
    private readonly string _container;
    private readonly string _sas;
    private readonly HttpClient _http;

    public BlobClient(string containerUrl, string sas)
    {
        _container = containerUrl.TrimEnd('/');
        _sas = sas.TrimStart('?');
        _http = new HttpClient(new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.None,
            ConnectTimeout = TimeSpan.FromSeconds(30),
        })
        { Timeout = Timeout.InfiniteTimeSpan };
        _http.DefaultRequestHeaders.Add("x-ms-version", ApiVersion);
    }

    /// <summary>Every blob name that starts with <paramref name="prefix"/> (e.g. "X64 Intel/FalconSensor_Windows/").</summary>
    public async Task<List<string>> ListAsync(string prefix, CancellationToken ct)
    {
        var names = new List<string>();
        string? marker = null;
        do
        {
            string url = $"{_container}?restype=container&comp=list&maxresults=1000&prefix={Uri.EscapeDataString(prefix)}"
                         + (marker is null ? "" : $"&marker={Uri.EscapeDataString(marker)}") + "&" + _sas;
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromMinutes(2));
            using var resp = await _http.GetAsync(url, cts.Token).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode) throw new BlobException($"listing '{prefix}' failed: HTTP {(int)resp.StatusCode} {resp.ReasonPhrase}");
            var xml = XDocument.Parse(await resp.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false));
            names.AddRange(xml.Descendants("Blob").Select(b => (string?)b.Element("Name")).OfType<string>());
            marker = (string?)xml.Root?.Element("NextMarker");
            if (string.IsNullOrEmpty(marker)) marker = null;
            if (names.Count > 20_000) throw new BlobException($"'{prefix}' has too many files");
        } while (marker is not null);
        return names;
    }

    /// <summary>Downloads one blob to <paramref name="file"/>.</summary>
    public async Task DownloadAsync(string blobName, string file, TimeSpan limit, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(limit);
        using var resp = await _http.GetAsync(BlobUrl(blobName), HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode) throw new BlobException($"downloading '{blobName}' failed: HTTP {(int)resp.StatusCode} {resp.ReasonPhrase}");
        long? expected = resp.Content.Headers.ContentLength;
        await using (var fs = new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, useAsync: true))
            await resp.Content.CopyToAsync(fs, cts.Token).ConfigureAwait(false);
        long got = new FileInfo(file).Length;
        if (expected is { } e && e != got) throw new BlobException($"'{blobName}' downloaded {got} of {e} bytes");
    }

    /// <summary>Adds a new blob. Never replaces one (If-None-Match: *), so the key only needs "create".</summary>
    public async Task UploadNewAsync(string blobName, byte[] content, string contentType, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromMinutes(2));
        using var req = new HttpRequestMessage(HttpMethod.Put, BlobUrl(blobName)) { Content = new ByteArrayContent(content) };
        req.Content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        req.Headers.Add("x-ms-blob-type", "BlockBlob");
        req.Headers.IfNoneMatch.Add(EntityTagHeaderValue.Any);
        using var resp = await _http.SendAsync(req, cts.Token).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode) throw new BlobException($"uploading '{blobName}' failed: HTTP {(int)resp.StatusCode} {resp.ReasonPhrase}");
    }

    private string BlobUrl(string blobName) =>
        string.Create(CultureInfo.InvariantCulture, $"{_container}/{string.Join('/', blobName.Split('/').Select(Uri.EscapeDataString))}?{_sas}");

    public void Dispose() => _http.Dispose();
}

public sealed class BlobException(string message) : Exception(message);
