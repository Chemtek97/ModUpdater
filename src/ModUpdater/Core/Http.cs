using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;

namespace ModUpdater.Core
{
    public sealed class HttpText
    {
        public string Body;
        public WebHeaderCollection Headers = new WebHeaderCollection();
    }

    /// <summary>
    /// Einfache HTTP-Helfer auf Basis von HttpWebRequest. Unterstützt zusätzlich lokale Pfade / file://-URLs
    /// (nur für Tests über die Debug-Optionen relevant).
    /// </summary>
    public static class Http
    {
        public static int TimeoutMs = 30000;
        public static int ReadWriteTimeoutMs = 120000;

        public static Uri ToUri(string pathOrUrl)
        {
            if (Uri.TryCreate(pathOrUrl, UriKind.Absolute, out var u) &&
                (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeFile))
                return u;
            return new Uri(Path.GetFullPath(pathOrUrl));
        }

        public static HttpText GetText(string url, string service, IDictionary<string, string> headers = null)
        {
            var uri = ToUri(url);
            if (uri.IsFile)
            {
                try { return new HttpText { Body = File.ReadAllText(uri.LocalPath, Encoding.UTF8) }; }
                catch (Exception ex) { throw new FriendlyException(service + ": Datei nicht lesbar (" + ex.Message + ")", ex); }
            }

            var req = (HttpWebRequest)WebRequest.Create(uri);
            req.UserAgent = AppInfo.UserAgent;
            req.Accept = "application/json";
            req.Timeout = TimeoutMs;
            req.ReadWriteTimeout = ReadWriteTimeoutMs;
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            if (headers != null)
                foreach (var kv in headers)
                {
                    if (string.Equals(kv.Key, "Accept", StringComparison.OrdinalIgnoreCase)) req.Accept = kv.Value;
                    else req.Headers[kv.Key] = kv.Value;
                }

            try
            {
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var reader = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    return new HttpText { Body = reader.ReadToEnd(), Headers = resp.Headers };
                }
            }
            catch (WebException ex) { throw Translate(ex, service); }
            catch (IOException ex) { throw new FriendlyException("Verbindung zu " + service + " wurde unterbrochen (" + ex.Message + ").", ex); }
        }

        /// <summary>Lädt eine Datei herunter. Bricht bei Abbruch-Anforderung mit OperationCanceledException ab.</summary>
        public static void Download(string url, string targetFile, string service, CancellationToken ct)
        {
            var uri = ToUri(url);
            if (uri.IsFile)
            {
                try { File.Copy(uri.LocalPath, targetFile, true); return; }
                catch (Exception ex) { throw new FriendlyException(service + ": Datei nicht lesbar (" + ex.Message + ")", ex); }
            }

            var req = (HttpWebRequest)WebRequest.Create(uri);
            req.UserAgent = AppInfo.UserAgent;
            req.Accept = "application/octet-stream";
            req.Timeout = TimeoutMs;
            req.ReadWriteTimeout = ReadWriteTimeoutMs;
            req.AllowAutoRedirect = true;

            try
            {
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var input = resp.GetResponseStream())
                using (var output = new FileStream(targetFile, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    var buffer = new byte[81920];
                    int read;
                    while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        ct.ThrowIfCancellationRequested();
                        output.Write(buffer, 0, read);
                    }
                }
            }
            catch (WebException ex) { throw Translate(ex, service); }
            catch (IOException ex) when (!(ex is FileNotFoundException))
            {
                throw new FriendlyException("Download von " + service + " fehlgeschlagen (" + ex.Message + ").", ex);
            }
        }

        public static FriendlyException Translate(WebException ex, string service)
        {
            switch (ex.Status)
            {
                case WebExceptionStatus.NameResolutionFailure:
                case WebExceptionStatus.ProxyNameResolutionFailure:
                    return new FriendlyException("Keine Verbindung zu " + service + " – bitte Internetverbindung prüfen.", ex);
                case WebExceptionStatus.ConnectFailure:
                    return new FriendlyException(service + " ist nicht erreichbar – bitte Internetverbindung prüfen oder später erneut versuchen.", ex);
                case WebExceptionStatus.Timeout:
                    return new FriendlyException(service + " antwortet nicht (Zeitüberschreitung). Bitte später erneut versuchen.", ex);
                case WebExceptionStatus.TrustFailure:
                case WebExceptionStatus.SecureChannelFailure:
                    return new FriendlyException("Sichere Verbindung zu " + service + " fehlgeschlagen (TLS). Bitte Datum/Uhrzeit des PCs prüfen.", ex);
            }

            if (ex.Response is HttpWebResponse resp)
            {
                int code = (int)resp.StatusCode;
                string body = "";
                try
                {
                    using (var r = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) body = r.ReadToEnd();
                }
                catch { }

                bool rateLimited = (code == 403 || code == 429) &&
                                   (resp.Headers["X-RateLimit-Remaining"] == "0" ||
                                    body.IndexOf("rate limit", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    code == 429);
                if (rateLimited)
                {
                    string when = "";
                    if (long.TryParse(resp.Headers["X-RateLimit-Reset"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var reset))
                    {
                        var local = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(reset).ToLocalTime();
                        when = " Wieder möglich ab ca. " + local.ToString("HH:mm") + " Uhr.";
                    }
                    return new FriendlyException(service + ": Zu viele Anfragen in kurzer Zeit (Limit: 60 pro Stunde je Internetanschluss)." +
                                                 when + " Bitte später erneut starten.", ex);
                }
                if (code == 404) return new FriendlyException(service + ": nicht gefunden (HTTP 404).", ex);
                if (code >= 500) return new FriendlyException(service + " hat gerade Probleme (HTTP " + code + "). Bitte später erneut versuchen.", ex);
                return new FriendlyException(service + " meldet einen Fehler (HTTP " + code + ").", ex);
            }

            return new FriendlyException("Verbindung zu " + service + " fehlgeschlagen (" + ex.Message + ").", ex);
        }
    }
}
