using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Diagnostics;

public class Options
{
    public string Folder, Start, End, Since, Until;
    public int Format, Quality, Language, Mode, Limit;
    public bool Subs, Thumb, Embed, Shorts, Replays, Clip;
    internal readonly string CaptionTemp = ".vd-" + Guid.NewGuid().ToString("N").Substring(0, 12);
}

public static class Download
{
    private static readonly int[] Heights = { 0, 4320, 2160, 1440, 1080, 720, 480, 360 };
    private static readonly string[] Languages = { "ko", "en", "ja", "ko,en" };

    public static string Validate(string url)
    {
        if (String.IsNullOrWhiteSpace(url)) return "다운로드할 영상 주소를 입력해 주세요.";
        Uri parsed;
        string value = url.Trim();
        if (value.Length > 16000 || value.IndexOfAny(new[] { '"', '\\' }) >= 0 ||
            !Uri.TryCreate(value, UriKind.Absolute, out parsed) ||
            (parsed.Scheme != Uri.UriSchemeHttp && parsed.Scheme != Uri.UriSchemeHttps) ||
            String.IsNullOrEmpty(parsed.Host) || !String.IsNullOrEmpty(parsed.UserInfo))
            return "http:// 또는 https://로 시작하는 영상 주소를 확인해 주세요.";
        foreach (char c in value)
            if (Char.IsControl(c) || Char.IsWhiteSpace(c)) return "공백 없이 영상 주소 한 개만 입력해 주세요.";
        return null;
    }

    // ProcessStartInfo.Arguments on .NET Framework uses Windows command line quoting.
    // Double backslashes preceding a quote, including the closing quote on drive roots.
    private static string Quote(string value)
    {
        var text = new StringBuilder("\"");
        int slashes = 0;
        foreach (char c in value)
        {
            if (c == '\\') { slashes++; continue; }
            text.Append('\\', c == '"' ? 2 * slashes + 1 : slashes);
            text.Append(c);
            slashes = 0;
        }
        return text.Append('\\', 2 * slashes).Append('"').ToString();
    }

    // Prefer the short edge of portrait video. Keep an explicit limit instead of
    // using -S res:N, which can select larger formats when nothing smaller exists.
    private static string VideoSelector(int height)
    {
        if (height == 0) return "bv*+ba/b";
        string portrait = "[aspect_ratio<1][width<=" + height + "]";
        string landscape = "[height<=" + height + "]";
        return "bv*" + portrait + "+ba/b" + portrait + "/bv*" + landscape + "+ba/b" + landscape;
    }

    static readonly string[] Audio = {"", "", "mp3", "wav", "flac", "m4a"};

    static int Seconds(string value)
    {
        var m = Regex.Match((value ?? "").Trim(), @"^(?:([0-9]{1,4}):)?([0-9]{1,4}):([0-5][0-9])$");
        if (!m.Success) return -1;
        int h = m.Groups[1].Success ? int.Parse(m.Groups[1].Value) : 0, min = int.Parse(m.Groups[2].Value);
        if (m.Groups[1].Success && min > 59) return -1;
        return h * 3600 + min * 60 + int.Parse(m.Groups[3].Value);
    }

    static string Channel(string url)
    {
        var uri = new Uri(url.Trim());
        if (!Regex.IsMatch(uri.Host, @"^(?:(?:www|m|music)\.)?youtube\.com$", RegexOptions.IgnoreCase)) return null;
        var match = Regex.Match(uri.AbsolutePath, @"^/(@[^/]+|(?:channel|c|user)/[^/]+)(?:/(?:videos|shorts|featured|streams|playlists|community|posts|about|live))?/?$", RegexOptions.IgnoreCase);
        return match.Success ? "https://www.youtube.com/" + match.Groups[1].Value : null;
    }

    public static string Check(string url, Options o)
    {
        string error = Validate(url);
        if (error != null) return error;
        if (o == null || o.Format < 0 || o.Format > 7 || o.Language < 0 || o.Language >= Languages.Length ||
            o.Quality < 0 || o.Quality >= Heights.Length || o.Mode < 0 || o.Mode > 2)
            return "저장 옵션을 확인하세요.";
        if (o.Mode == 2 && Channel(url) == null)
            return "유튜브 채널 주소를 입력하세요. 예) https://www.youtube.com/@채널명";
        if (o.Mode > 0)
        {
            DateTime since = DateTime.MinValue, until = DateTime.MaxValue;
            if ((!string.IsNullOrWhiteSpace(o.Since) && !DateTime.TryParseExact(o.Since.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out since)) ||
                (!string.IsNullOrWhiteSpace(o.Until) && !DateTime.TryParseExact(o.Until.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out until)))
                return "업로드 날짜를 연-월-일 형식으로 입력하세요. 예) 2025-04-01";
            if (since > until) return "시작 날짜가 종료 날짜보다 늦습니다.";
            if (o.Limit < 0) return "영상 개수는 0 이상의 정수를 입력하세요.";
        }
        if (o.Clip && o.Format < 6)
        {
            int start = Seconds(o.Start), end = Seconds(o.End);
            if (start < 0 || end < 0) return "시작과 종료 시각을 분:초 또는 시:분:초 형식으로 입력하세요.";
            if (end <= start) return "종료 시각은 시작 시각보다 늦어야 합니다.";
        }
        return null;
    }

    static string ClipSuffix(Options o)
    {
        return " [" + Seconds(o.Start) + "s-" + Seconds(o.End) + "s]";
    }

    public static string Args(string url, string tools, Options o, bool preview)
    {
        var error = Check(url, o);
        if (error != null) throw new ArgumentException(error);
        bool video = o.Format <= 1, audio = o.Format >= 2 && o.Format <= 5;
        bool clip = o.Clip && (video || audio), embed = video && o.Embed;
        bool subs = o.Format == 6 || embed || (o.Subs && o.Format < 6);
        bool thumb = o.Format == 7 || o.Thumb;
        var a = new List<string> {
            "--ignore-config", "--no-plugin-dirs", "--windows-filenames", "--encoding", "utf-8", "--color", "never",
            "--ffmpeg-location", tools, "--js-runtimes", "deno:" + Path.Combine(tools, "deno.exe")
        };
        if (o.Mode == 0) a.AddRange(new[] { "--no-playlist", "--playlist-items", "1" });
        else
        {
            a.AddRange(new[] { "--yes-playlist", "--lazy-playlist", "--no-break-per-input" });
            if (!string.IsNullOrWhiteSpace(o.Since)) a.AddRange(new[] { "--dateafter", o.Since.Trim().Replace("-", "") });
            if (!string.IsNullOrWhiteSpace(o.Until)) a.AddRange(new[] { "--datebefore", o.Until.Trim().Replace("-", "") });
            if (!preview && o.Limit > 0) a.AddRange(new[] { "--max-downloads", o.Limit.ToString(CultureInfo.InvariantCulture) });
            // Skip ongoing streams so an unattended playlist cannot record indefinitely.
            a.AddRange(new[] { "--match-filters", "!is_live & !is_upcoming" });
        }
        if (video)
        {
            a.AddRange(new[] { "-f", VideoSelector(Heights[o.Quality]) });
            if (o.Format == 0)
                a.AddRange(new[] { "--merge-output-format", "mp4", "--remux-video", "mp4", "-S", "res,fps,vcodec:h264,acodec:aac" });
            else if (embed)
                a.AddRange(new[] { "--merge-output-format", "mkv", "--remux-video", "mkv" });
        }
        else if (audio) a.AddRange(new[] {"-f", "ba/b"});
        if (preview)
        {
            a.AddRange(new[] {
                "--simulate", "--max-downloads", "1", "--print",
                "video:PREVIEW|%(.{title,thumbnail,thumbnails,duration,tbr,asr,audio_channels,filesize,filesize_approx,requested_formats,webpage_url,id})j" });
        }
        else
        {
            string suffix = audio ? " [" + Audio[o.Format].ToUpperInvariant() + "]" : o.Format == 1 ? " [원본]" : "";
            if (video && Heights[o.Quality] != 0) suffix += " [%(resolution)s]";
            if (embed) suffix += " [" + Languages[o.Language].Replace(",", "+") + "]";
            if (clip) suffix += ClipSuffix(o);
            string prefix = o.Mode == 0 ? "" : o.Mode == 2 ? "%(channel,uploader,playlist_title|채널).32s/" :
                "%(playlist_title|재생목록).32s/%(playlist_index)03d - ";
            string stem = prefix + "%(title).80s [%(id).32s]" + suffix;
            a.AddRange(new[] {
                "--no-simulate", "--no-overwrites", "--no-post-overwrites", "--paths", o.Folder, "--output", stem + ".%(ext)s",
                "--newline", "--progress", "--progress-delta", "0.25",
                "--progress-template", "download:PROG|%(progress._percent_str)s|%(progress._speed_str)s|%(progress._eta_str)s",
                "--print", "video:ITEM|%(playlist_index)s|%(playlist_count,n_entries)s|%(title)S",
                "--print", "video:KEY|%(extractor_key)s|%(id)S"
            });
            if (audio) a.AddRange(new[] { "-x", "--audio-format", Audio[o.Format], "--audio-quality", "0" });
            if (clip) a.AddRange(new[] { "--download-sections", "*" + Seconds(o.Start) + "-" + Seconds(o.End), "--force-keyframes-at-cuts" });
            if (video || audio) a.AddRange(new[] { "--print", "after_move:FILE|%(filepath)s" });
            else a.Add("--skip-download");
            if (subs)
            {
                // yt-dlp fetches subtitles before the media. Optional subtitle
                // failures must not abort it. Queue still rejects ERROR lines,
                // failed exits and missing media. Subtitle-only jobs stay strict.
                if (video || audio) a.Add("--ignore-errors");
                var host = new Uri(url.Trim()).Host;
                if (host == "youtu.be" || host == "youtube.com" || host.EndsWith(".youtube.com", StringComparison.OrdinalIgnoreCase))
                    a.AddRange(new[] { "--sleep-subtitles", "5" });
                a.AddRange(new[] { "--write-subs", "--write-auto-subs", "--sub-langs", Languages[o.Language],
                    "--sub-format", "srt/vtt/best", "--convert-subs", "srt",
                    "--print", "after_video:SUB|%(requested_subtitles.:.filepath)j" });
                if (clip) a.AddRange(new[] { "--output", "subtitle:" + stem + o.CaptionTemp + ".%(ext)s" });
                if (embed && !clip) a.Add("--embed-subs");
            }
            if (thumb) a.AddRange(new[] { "--write-thumbnail", "--convert-thumbnails", "jpg", "--print", "after_video:THUMB|%(thumbnails.:.filepath)j" });
        }
        a.Add("--");
        if (o.Mode == 2)
        {
            var channel = Channel(url);
            a.Add(channel + "/videos");
            if (o.Shorts) a.Add(channel + "/shorts");
            if (o.Replays) a.Add(channel + "/streams");
        }
        else a.Add(url.Trim());
        return String.Join(" ", a.ConvertAll(Quote));
    }

    static long Stamp(string time)
    {
        string[] p = time.Split(':', ',', '.');
        return ((long.Parse(p[0]) * 60 + long.Parse(p[1])) * 60 + long.Parse(p[2])) * 1000 + long.Parse(p[3]);
    }
    static string Stamp(long t)
    {
        return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}:{2:00},{3:000}",
            t / 3600000, t / 60000 % 60, t / 1000 % 60, t % 1000);
    }

    static string Cut(string data, long start, long end)
    {
        var timing = new Regex(@"^\s*(?:[0-9]+\s*\n)?([0-9]{1,6}:\d\d:\d\d[,.]\d\d\d)\s*-->\s*([0-9]{1,6}:\d\d:\d\d[,.]\d\d\d)[^\n]*\n(.+)$", RegexOptions.Singleline);
        int index = 0, parsed = 0;
        var result = new StringBuilder();
        foreach (var part in Regex.Split(data.Replace("\r", "").Trim(), @"\n[ \t]*\n+"))
        {
            var m = timing.Match(part);
            if (!m.Success) continue;
            parsed++;
            long from = Math.Max(Stamp(m.Groups[1].Value), start);
            long to = Math.Min(Stamp(m.Groups[2].Value), end);
            if (from >= to) continue;
            result.AppendLine((++index).ToString()).AppendLine(Stamp(from - start) + " --> " + Stamp(to - start));
            result.AppendLine(m.Groups[3].Value.Trim().Replace("\n", "\r\n")).AppendLine();
        }
        if (parsed == 0 && !string.IsNullOrWhiteSpace(data)) throw new IOException("SRT 자막 시각을 읽을 수 없습니다.");
        return result.ToString();
    }

    static void EmbedClip(string tools, string video, List<string> subtitles)
    {
        string ext = Path.GetExtension(video).ToLowerInvariant();
        if (ext != ".mp4" && ext != ".mkv") throw new IOException("이 형식의 구간 영상에 자막을 넣을 수 없습니다.");
        string temp = Path.Combine(Path.GetDirectoryName(video), ".clip-" + Guid.NewGuid().ToString("N") + ext);
        var args = new List<string> {"-nostdin", "-n", "-v", "error", "-i", video};
        foreach (string sub in subtitles) args.AddRange(new[] {"-i", sub});
        args.AddRange(new[] {"-map", "0:v", "-map", "0:a?"});
        for (int i = 0; i < subtitles.Count; i++) args.AddRange(new[] {"-map", (i + 1) + ":0"});
        args.AddRange(new[] {"-c", "copy", "-c:s", ext == ".mp4" ? "mov_text" : "srt"});
        for (int i = 0; i < subtitles.Count; i++)
        {
            string lang = Path.GetExtension(Path.GetFileNameWithoutExtension(subtitles[i]));
            args.AddRange(new[] {"-metadata:s:s:" + i, "language=" + (lang == ".ko" ? "kor" : lang == ".ja" ? "jpn" : "eng")});
        }
        args.Add(temp);
        try
        {
            var info = new ProcessStartInfo(Path.Combine(tools, "ffmpeg.exe"), string.Join(" ", args.ConvertAll(Quote))) {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = tools
            };
            using (var process = Process.Start(info))
            {
                if (!process.WaitForExit(600000))
                {
                    try { process.Kill(); } catch {}
                    throw new IOException("구간 영상 자막 합치기 시간이 초과되었습니다.");
                }
                if (process.ExitCode != 0 || !File.Exists(temp)) throw new IOException("구간 자막을 별도 SRT 파일로 저장했지만 영상에 넣지 못했습니다.");
            }
            Portable.Replace(temp, video);
        }
        finally { try { if (File.Exists(temp)) File.Delete(temp); } catch {} }
    }

    // yt-dlp only cuts the media streams. Read full-length captions exclusively
    // from the per-request temporary name, never from a user's existing SRT.
    public static string[] SyncClip(string tools, string videoPath, string[] subPaths, Options o)
    {
        if (!o.Clip || o.Format >= 6 || subPaths == null || subPaths.Length == 0) return subPaths;
        string video = Path.GetFullPath(videoPath);
        string stem = Path.Combine(Path.GetDirectoryName(video), Path.GetFileNameWithoutExtension(video));
        string root = Path.GetFullPath(o.Folder).TrimEnd('\\') + "\\";
        if (!stem.StartsWith(root, StringComparison.OrdinalIgnoreCase) || !stem.EndsWith(ClipSuffix(o), StringComparison.Ordinal) || !File.Exists(video))
            throw new IOException("구간 영상 경로를 확인하세요.");
        var result = new List<string>();
        var raw = new List<string>();
        long start = Seconds(o.Start) * 1000L, end = Seconds(o.End) * 1000L;
        foreach (var path in subPaths)
        {
            // Some yt-dlp versions report the default filepath in after_video
            // even when the custom subtitle template is used on disk.
            string reported = Path.GetFullPath(path);
            string lang = Path.GetExtension(Path.GetFileNameWithoutExtension(reported));
            string source = stem + o.CaptionTemp + lang + ".srt";
            string output = stem + lang + ".srt";
            if ((lang != ".ko" && lang != ".en" && lang != ".ja") ||
                !(reported.Equals(source, StringComparison.OrdinalIgnoreCase) || reported.Equals(output, StringComparison.OrdinalIgnoreCase)))
                throw new IOException("구간 자막 파일의 형식이나 경로를 확인하세요.");
            if (!File.Exists(source))
            {
                if (!File.Exists(output)) throw new IOException("구간 자막 원본이 없습니다.");
                result.Add(output);
                continue;
            }
            if ((File.GetAttributes(source) & FileAttributes.ReparsePoint) != 0) throw new IOException("자막 바로가기는 처리할 수 없습니다.");
            string cut = Cut(File.ReadAllText(source), start, end);
            raw.Add(source);
            if (cut.Length == 0) continue;
            if (!File.Exists(output))
            {
                using (var stream = new FileStream(output, FileMode.CreateNew, FileAccess.Write))
                using (var writer = new StreamWriter(stream, new UTF8Encoding(false))) writer.Write(cut);
            }
            result.Add(output);
        }
        if (o.Embed && o.Format < 2 && result.Count > 0) EmbedClip(tools, video, result);
        foreach (var path in raw) File.Delete(path);
        return result.ToArray();
    }

    public static bool Progress(string line, out double percent, out string detail)
    {
        percent = -1;
        detail = "";
        if (String.IsNullOrWhiteSpace(line)) return false;
        string[] fields = line.Trim().Split('|');
        if (fields.Length != 4 || fields[0] != "PROG") return false;
        double parsed;
        if (Double.TryParse(fields[1].Trim().TrimEnd('%'), NumberStyles.Float,
                            CultureInfo.InvariantCulture, out parsed) && parsed >= 0 && !Double.IsInfinity(parsed))
            percent = Math.Min(100, parsed);
        string speed = fields[2].Trim(), eta = fields[3].Trim();
        if (speed.Length > 0 && Char.IsDigit(speed[0])) detail = speed;
        if (eta.Length > 0 && Char.IsDigit(eta[0]))
            detail += (detail.Length == 0 ? "" : "  ·  ") + "남은 시간 " + eta;
        return true;
    }
}
