using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using Map = System.Collections.Generic.Dictionary<string, object>;

// Inspect local files only. A printed output path can be an empty container,
// an error page served with HTTP 200, or a leftover from a failed conversion.
public sealed class MediaCheck
{
    public bool InvalidContent;
    public bool Valid, Embedded, HasAudio;
    public int TrackCount;
    public string Error;

    static readonly Regex timing = new Regex(
        @"^\s*(\d{1,6}:[0-5]\d:[0-5]\d[,.]\d{3})\s*-->\s*(\d{1,6}:[0-5]\d:[0-5]\d[,.]\d{3})(?:\s+.*)?$");

    static long Time(string value)
    {
        var t = value.Split(':', ',', '.');
        return ((long.Parse(t[0]) * 60 + int.Parse(t[1])) * 60 + int.Parse(t[2])) * 1000 + int.Parse(t[3]);
    }

    public static bool Caption(string path)
    {
        try
        {
            if (!File.Exists(path) || !path.EndsWith(".srt", StringComparison.OrdinalIgnoreCase)) return false;
            using (var input = File.OpenText(path))
            {
                string line;
                while ((line = input.ReadLine()) != null)
                {
                    var cue = timing.Match(line);
                    if (cue.Success && Time(cue.Groups[2].Value) > Time(cue.Groups[1].Value)
                        && !string.IsNullOrWhiteSpace(input.ReadLine())) return true;
                }
            }
        }
        catch (IOException) {}
        catch (UnauthorizedAccessException) {}
        catch (FormatException) {}
        return false;
    }

    public static bool Picture(string path)
    {
        try
        {
            if (!File.Exists(path) || !Regex.IsMatch(path, @"\.jpe?g$", RegexOptions.IgnoreCase)) return false;
            using (var s = File.OpenRead(path))
            {
                if (s.Length < 8 || s.ReadByte() != 255 || s.ReadByte() != 216 || s.ReadByte() != 255) return false;
                s.Position = 0;
                using (var image = Image.FromStream(s, false, true))
                    return image.RawFormat.Guid == ImageFormat.Jpeg.Guid && image.Width > 0 && image.Height > 0;
            }
        }
        catch (IOException) {}
        catch (UnauthorizedAccessException) {}
        catch (ArgumentException) {}
        catch (OutOfMemoryException) {} // GDI+ also reports malformed images this way.
        catch (System.Runtime.InteropServices.ExternalException) {}
        return false;
    }

    static object Get(Map m, string name)
    {
        object value;
        return m != null && m.TryGetValue(name, out value) ? value : null;
    }

    static double Number(Map m, string name)
    {
        double n;
        return double.TryParse(Convert.ToString(Get(m, name), CultureInfo.InvariantCulture),
            NumberStyles.Float, CultureInfo.InvariantCulture, out n) ? n : 0;
    }

    static Map Probe(string tools, string path)
    {
        // Count a bounded sample of packets instead of scanning an entire 4K file.
        const string args = "-v error -protocol_whitelist file -read_intervals %+#128 -count_packets " +
            "-show_entries format=format_name,duration:stream=codec_type,codec_name,width,height,channels,duration,nb_read_packets:" +
            "stream_disposition=attached_pic:stream_tags=language -of json -i ";
        var start = new ProcessStartInfo(Path.Combine(tools, "ffprobe.exe"), args + "\"" + Path.GetFullPath(path) + "\"") {
            WorkingDirectory = tools, CreateNoWindow = true, UseShellExecute = false,
            RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = Encoding.UTF8
        };
        using (var p = Process.Start(start))
        {
            var output = p.StandardOutput.ReadToEndAsync();
            var errors = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(30000))
            {
                try { p.Kill(); } catch {}
                throw new IOException("미디어 파일 검사 시간이 초과됐습니다.");
            }
            if (p.ExitCode != 0 || output.Result.Length == 0) return null;
            // A fast-start MP4 can retain a complete stream table even when its
            // media payload was cut off in transit. ffprobe may still exit 0.
            if (errors.Result.IndexOf("partial file", StringComparison.OrdinalIgnoreCase) >= 0)
                throw new InvalidDataException("파일이 중간에 끊겨 재생할 수 없습니다. 다시 받아 주세요.");
            return new JavaScriptSerializer().DeserializeObject(output.Result) as Map;
        }
    }

    public static MediaCheck Inspect(string tools, string path, Options o)
    {
        var result = new MediaCheck { Error = "저장된 파일을 찾지 못했습니다." };
        if (!File.Exists(path)) return result;
        try
        {
            bool video = o.Format < 2;
            result.Error = o.Clip ? "구간에 재생할 내용이 없습니다. 시작 시각과 영상 길이를 확인하세요." :
                video ? "재생할 수 있는 영상이 없습니다. 파일을 확인하세요." : "재생할 수 있는 음원이 없습니다. 파일을 확인하세요.";
            var data = Probe(tools, path);
            var streams = Get(data, "streams") as object[];
            if (streams == null || streams.Length == 0) { result.InvalidContent = true; return result; }
            var format = Get(data, "format") as Map;
            string container = Get(format, "format_name") as string ?? "";
            string expected = new[] { "mp4", "", "mp3", "wav", "flac", "m4a" }[o.Format];
            if (expected != "" && (!container.Split(',').Contains(expected)
                || !path.EndsWith("." + expected, StringComparison.OrdinalIgnoreCase)))
            {
                result.Error = "요청한 " + expected.ToUpperInvariant() + " 형식으로 변환되지 않았습니다.";
                return result;
            }
            var languages = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var stream in streams.OfType<Map>())
            {
                string type = Get(stream, "codec_type") as string;
                if (type == "subtitle")
                {
                    result.TrackCount++;
                    languages.Add(Get(Get(stream, "tags") as Map, "language") as string ?? "");
                    continue;
                }
                if (string.IsNullOrEmpty(Get(stream, "codec_name") as string)) continue;
                if (type == "audio" && Number(stream, "channels") > 0) result.HasAudio = true;
                if (video)
                {
                    if (type != "video" || Number(stream, "width") <= 0 || Number(stream, "height") <= 0 ||
                        Number(Get(stream, "disposition") as Map, "attached_pic") != 0) continue;
                }
                else if (type != "audio" || Number(stream, "channels") <= 0) continue;
                bool duration = Number(stream, "duration") > 0 || Number(format, "duration") > 0;
                // Some original streams have no reported duration. Require actual packets in that case.
                if (duration || (o.Format == 1 && !o.Clip && Number(stream, "nb_read_packets") > 1))
                    result.Valid = true;
            }
            bool ko = languages.Contains("kor") || languages.Contains("ko");
            bool en = languages.Contains("eng") || languages.Contains("en");
            bool ja = languages.Contains("jpn") || languages.Contains("ja");
            result.Embedded = o.Language == 0 ? ko : o.Language == 1 ? en : o.Language == 2 ? ja : ko && en;
            if (result.Valid) result.Error = "";
        }
        catch (InvalidDataException e) { result.InvalidContent = true; result.Error = e.Message; }
        catch (IOException e) { result.Error = e.Message; }
        catch (Exception e) { result.Error = "미디어 파일 검사 실패 · " + e.Message; }
        return result;
    }
}
