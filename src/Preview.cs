using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Windows.Media.Imaging;
using Map = System.Collections.Generic.Dictionary<string, object>;

public class PreviewData
{
    public string Title, Meta;
    readonly List<Uri> images = new List<Uri>();

    static object Get(Map data, string key)
    {
        object value;
        return data != null && data.TryGetValue(key, out value) ? value : null;
    }
    static string Text(Map data, string key)
    {
        string s = Get(data, key) as string;
        return String.IsNullOrWhiteSpace(s) || s == "NA" ? "" : s.Trim();
    }
    static double Number(Map data, string key)
    {
        double n;
        string value = Convert.ToString(Get(data, key), CultureInfo.InvariantCulture);
        return Double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out n)
            && n > 0 && !Double.IsInfinity(n) ? n : 0;
    }
    static double Seconds(string time, double fallback)
    {
        if (String.IsNullOrWhiteSpace(time)) return fallback;
        double total = 0;
        foreach (string part in time.Trim().Split(':'))
        {
            double n;
            if (!Double.TryParse(part, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out n)
                || n < 0 || n > 9999999) return fallback;
            total = total * 60 + n;
        }
        return total;
    }
    static string Duration(double seconds)
    {
        if (seconds <= 0 || seconds > 3153600000) return "길이 미상";
        long n = (long)Math.Max(1, Math.Round(seconds));
        return (n >= 3600 ? (n / 3600).ToString("00") + ":" : "")
            + ((n / 60) % 60).ToString("00") + ":" + (n % 60).ToString("00");
    }
    static string Size(double bytes)
    {
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        int i = 0;
        while (bytes >= 1000 && i < units.Length - 1) { bytes /= 1000; i++; }
        return bytes.ToString("0.#", CultureInfo.InvariantCulture) + " " + units[i];
    }
    static double StreamBytes(Map data, double duration)
    {
        double size = Number(data, "filesize");
        if (size == 0) size = Number(data, "filesize_approx");
        if (size == 0) size = Number(data, "tbr") * duration * 125;
        return size;
    }
    static double SourceBytes(Map data, double duration)
    {
        object[] tracks = Get(data, "requested_formats") as object[];
        if (tracks != null && tracks.Length > 0)
        {
            // If a track has no estimate, fall back to the aggregate metadata.
            double sum = 0;
            foreach (object track in tracks)
            {
                double bytes = StreamBytes(track as Map, duration);
                if (bytes == 0) return StreamBytes(data, duration);
                sum += bytes;
            }
            return sum;
        }
        return StreamBytes(data, duration);
    }
    public static PreviewData Parse(string json, int format, bool clip, string start, string end)
    {
        var result = new PreviewData { Title = "제목 미상", Meta = "길이 및 용량 정보 없음" };
        if (String.IsNullOrWhiteSpace(json)) return result;
        if (json.StartsWith("PREVIEW|", StringComparison.Ordinal)) json = json.Substring(8);
        Map data;
        try { data = new JavaScriptSerializer { MaxJsonLength = 8388608 }.DeserializeObject(json) as Map; }
        catch (ArgumentException) { return result; }
        catch (InvalidOperationException) { return result; }
        if (data == null) return result;
        string title = Text(data, "title");
        if (title.Length == 0) title = Text(data, "id");
        if (title.Length > 0) result.Title = Regex.Replace(title, @"\s+", " ");
        double full = Number(data, "duration");
        double length = full;
        double bytes = SourceBytes(data, full);
        if (clip && format < 6)
        {
            double stop = Seconds(end, full);
            if (full > 0) stop = Math.Min(stop, full);
            length = Math.Max(0, stop - Seconds(start, 0));
            bytes = full > 0 ? bytes * length / full : Number(data, "tbr") * length * 125;
        }
        string sizeName = format >= 2 && format <= 5 ? "변환 전 약 " : "약 ";
        if (format == 3 && Number(data, "asr") > 0 && Number(data, "audio_channels") > 0 && length > 0)
        {
            bytes = Number(data, "asr") * Number(data, "audio_channels") * 2 * length;
            sizeName = "WAV 약 ";
        }
        string size = bytes > 0 && !Double.IsInfinity(bytes) ? sizeName + Size(bytes) : "용량 미상";
        if (format == 6) size = "자막만 저장";
        if (format == 7) size = "썸네일만 저장";
        result.Meta = (clip && format < 6 ? "구간 " : "") + Duration(length) + "  ·  " + size;

        // WPF decodes JPEGs without a WebP codec. Prefer supplied image URLs.
        result.AddImage(Text(data, "thumbnail"));
        object[] thumbs = Get(data, "thumbnails") as object[];
        if (thumbs != null)
            for (int i = thumbs.Length - 1; i >= 0 && result.images.Count < 2; i--)
                result.AddImage(Text(thumbs[i] as Map, "url"));
        string id = Text(data, "id");
        Uri page;
        if (Uri.TryCreate(Text(data, "webpage_url"), UriKind.Absolute, out page)
            && (page.Host == "youtu.be" || page.Host == "youtube.com" || page.Host.EndsWith(".youtube.com", StringComparison.OrdinalIgnoreCase))
            && Regex.IsMatch(id, @"^[a-zA-Z0-9_-]{11}$"))
            result.AddImage("https://i.ytimg.com/vi/" + id + "/hqdefault.jpg");
        return result;
    }
    void AddImage(string url)
    {
        Uri u;
        if (images.Count >= 2 || !Uri.TryCreate(url, UriKind.Absolute, out u)
            || u.Scheme != Uri.UriSchemeHttps || !u.IsDefaultPort || !String.IsNullOrEmpty(u.UserInfo)) return;
        // The payload is remote metadata. Never follow a thumbnail to an arbitrary host.
        if (!Regex.IsMatch(u.DnsSafeHost, @"^(?:(?:i[0-9]*|img)\.ytimg\.com|img\.youtube\.com|i\.vimeocdn\.com)$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) return;
        if (u.AbsolutePath.EndsWith(".webp", StringComparison.OrdinalIgnoreCase) ||
            u.AbsolutePath.IndexOf("/vi_webp/", StringComparison.OrdinalIgnoreCase) >= 0 || images.Contains(u)) return;
        images.Add(u);
    }
    public BitmapSource LoadImage()
    {
        const int limit = 3 * 1024 * 1024;
        foreach (Uri u in images)
        {
            try
            {
                if ((int)ServicePointManager.SecurityProtocol != 0)
                    ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
                var req = (HttpWebRequest)WebRequest.Create(u);
                req.AllowAutoRedirect = false;
                req.Timeout = 4000;
                req.ReadWriteTimeout = 3000;
                req.UserAgent = "VideoDock/2.0";
                using (var res = (HttpWebResponse)req.GetResponse())
                {
                    if (res.StatusCode != HttpStatusCode.OK || res.ContentLength > limit) continue;
                    using (Stream source = res.GetResponseStream())
                    using (var buffer = new MemoryStream())
                    {
                        var timer = System.Diagnostics.Stopwatch.StartNew();
                        byte[] chunk = new byte[8192];
                        int n;
                        while ((n = source.Read(chunk, 0, chunk.Length)) > 0)
                        {
                            if (buffer.Length + n > limit || timer.ElapsedMilliseconds > 4000)
                                throw new IOException("이미지 제한 초과");
                            buffer.Write(chunk, 0, n);
                        }
                        if (buffer.Length < 8) continue;
                        byte[] bytes = buffer.GetBuffer();
                        if (!(bytes[0] == 255 && bytes[1] == 216) && !(bytes[0] == 137 && bytes[1] == 80)) continue;
                        buffer.Position = 0;
                        var bitmap = new BitmapImage();
                        bitmap.BeginInit();
                        bitmap.CacheOption = BitmapCacheOption.OnLoad;
                        bitmap.DecodePixelWidth = 384;
                        bitmap.StreamSource = buffer;
                        bitmap.EndInit();
                        bitmap.Freeze();
                        return bitmap;
                    }
                }
            }
            catch (Exception) { /* A missing thumbnail must not suppress the media information. */ }
        }
        return null;
    }
}
