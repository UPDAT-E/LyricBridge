using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace LyricBridge
{
    // 本地曲库：foobar2000 播放本地文件时，取当前打开的音频文件路径，
    // 优先读取同目录同名的 .lrc，不经过在线匹配。
    internal static class LocalLyrics
    {
        private static readonly string[] AudioExtensions =
        {
            ".flac", ".mp3", ".wav", ".m4a", ".aac", ".ogg", ".opus", ".wma", ".ape", ".aiff", ".aif",
            ".alac", ".dsf", ".dff", ".mpc", ".wv", ".tak", ".tta", ".spx", ".mka", ".caf"
        };

        internal static bool TryReadFoobar(string player, string title, string artist, string album, out LyricDoc doc)
        {
            doc = null;
            if (string.IsNullOrEmpty(player) || !player.Contains("foobar2000", StringComparison.OrdinalIgnoreCase)) return false;
            if (string.IsNullOrWhiteSpace(title)) return false;
            string audio = FindFoobarAudioFile(title, artist, album);
            if (audio == null) return false;
            doc = AdjacentLrc(audio);
            return doc != null;
        }

        internal static LyricDoc AdjacentLrc(string audioPath)
        {
            try
            {
                string dir = Path.GetDirectoryName(audioPath);
                if (string.IsNullOrEmpty(dir)) return null;
                string stem = Path.GetFileNameWithoutExtension(audioPath);
                foreach (var ext in new[] { ".lrc", ".LRC", ".txt", ".TXT" })
                {
                    string file = Path.Combine(dir, stem + ext);
                    if (!File.Exists(file)) continue;
                    var info = new FileInfo(file);
                    if (info.Length == 0 || info.Length > 500_000) continue;
                    var doc = LyricLoader.FromText(ReadText(file), "local");
                    if (doc.Ok)
                    {
                        doc.Note = "本地 LRC · " + info.Name;
                        doc.Score = 1;
                        return doc;
                    }
                }
            }
            catch { }
            return null;
        }

        static LocalLyrics()
        {
            try { Encoding.RegisterProvider(CodePagesEncodingProvider.Instance); } catch { }
        }

        private static string ReadText(string file)
        {
            byte[] bytes = File.ReadAllBytes(file);
            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE) return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
            if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
            try
            {
                var strict = new UTF8Encoding(false, true);
                int offset = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF ? 3 : 0;
                return strict.GetString(bytes, offset, bytes.Length - offset);
            }
            catch (DecoderFallbackException)
            {
                // 兼容 GBK/ANSI 的旧 LRC
                try { return Encoding.GetEncoding(936).GetString(bytes); }
                catch { return Encoding.Latin1.GetString(bytes); }
            }
        }

        internal static string FindFoobarAudioFile(string title, string artist, string album)
        {
            try
            {
                var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var process in Process.GetProcessesByName("foobar2000"))
                {
                    try { CollectOpenAudioFiles(process.Id, files); }
                    catch { }
                    finally { try { process.Dispose(); } catch { } }
                }
                return PickBest(files, title, artist, album);
            }
            catch { return null; }
        }

        internal static string PickBest(IEnumerable<string> files, string title, string artist, string album)
        {
            var list = files.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (list.Count == 0) return null;
            if (list.Count == 1) return list[0];
            var ranked = list.Select(path => (Path: path, Score: PathScore(path, title, artist, album)))
                .OrderByDescending(x => x.Score).ToList();
            if (ranked[0].Score > 0) return ranked[0].Path;
            return null;
        }

        private static int PathScore(string path, string title, string artist, string album)
        {
            string stem = Regex.Replace(Path.GetFileNameWithoutExtension(path), @"^\s*\d+\s*[.\-_、]\s*", "");
            string stemKey = LyricLoader.Norm(stem);
            string titleKey = LyricLoader.Norm(title);
            int score = 0;
            if (titleKey.Length > 0 && stemKey.Length > 0)
            {
                if (stemKey == titleKey) score += 200;
                else if (stemKey.Contains(titleKey)) score += 150;
                else if (titleKey.Contains(stemKey) && stemKey.Length >= 2) score += 60;
            }
            string pathKey = LyricLoader.Norm(path);
            if (album.Length > 0 && pathKey.Contains(LyricLoader.Norm(album))) score += 20;
            if (artist.Length > 0 && pathKey.Contains(LyricLoader.Norm(artist))) score += 10;
            if (VersionKey(title) != VersionKey(stem)) score -= 120;
            return score;
        }

        private static string VersionKey(string value)
        {
            string raw = (value ?? "").ToLowerInvariant();
            string s = Regex.Replace(raw, @"\s+", "");
            var parts = new List<string>();
            if (s.Contains("offvocal") || raw.Contains("off vocal") || s.Contains("instrumental") || s.Contains("伴奏")) parts.Add("offvocal");
            if (s.Contains("live") || s.Contains("现场") || s.Contains("演唱会") || s.Contains("演唱會")) parts.Add("live");
            if (s.Contains("remix") || s.Contains("混音")) parts.Add("remix");
            if (s.Contains("acoustic") || s.Contains("不插电")) parts.Add("acoustic");
            return string.Join(",", parts);
        }

        // ---- 通过 foobar2000 进程的打开句柄定位正在播放的音频文件 ----

        private const int SystemExtendedHandleInformation = 64;
        private const uint ProcessDupHandle = 0x0040;
        private const uint DuplicateSameAccess = 0x00000002;
        private const int ErrorInfoLengthMismatch = unchecked((int)0xC0000004);

        [DllImport("ntdll.dll")]
        private static extern int NtQuerySystemInformation(int infoClass, IntPtr buffer, int length, out int returnLength);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint access, bool inheritHandle, int processId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GetCurrentProcess();

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool DuplicateHandle(IntPtr sourceProcess, IntPtr sourceHandle, IntPtr targetProcess,
            out IntPtr targetHandle, uint access, bool inheritHandle, uint options);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern uint GetFinalPathNameByHandleW(IntPtr handle, StringBuilder path, uint capacity, uint flags);

        private static void CollectOpenAudioFiles(int processId, HashSet<string> files)
        {
            IntPtr buffer = IntPtr.Zero;
            int size = 16 * 1024 * 1024;
            for (int attempt = 0; attempt < 4; attempt++)
            {
                buffer = Marshal.AllocHGlobal(size);
                int status = NtQuerySystemInformation(SystemExtendedHandleInformation, buffer, size, out int needed);
                if (status == ErrorInfoLengthMismatch)
                {
                    Marshal.FreeHGlobal(buffer);
                    buffer = IntPtr.Zero;
                    size = Math.Max(size * 2, needed + 1024 * 1024);
                    continue;
                }
                if (status != 0) { Marshal.FreeHGlobal(buffer); buffer = IntPtr.Zero; return; }
                try
                {
                    long count = Marshal.ReadIntPtr(buffer, 0).ToInt64();
                    int header = IntPtr.Size * 2;
                    int entrySize = IntPtr.Size * 3 + 16; // x64 entry is 40 bytes, x86 is 28
                    IntPtr process = OpenProcess(ProcessDupHandle, false, processId);
                    if (process == IntPtr.Zero) return;
                    try
                    {
                        IntPtr current = GetCurrentProcess();
                        for (long i = 0; i < count; i++)
                        {
                            IntPtr entry = buffer + header + (int)(i * entrySize);
                            long owner = Marshal.ReadIntPtr(entry, IntPtr.Size).ToInt64();
                            if (owner != processId) continue;
                            IntPtr source = Marshal.ReadIntPtr(entry, IntPtr.Size * 2);
                            if (!DuplicateHandle(process, source, current, out IntPtr dup, 0, false, DuplicateSameAccess)) continue;
                            try
                            {
                                var path = new StringBuilder(1024);
                                uint length = GetFinalPathNameByHandleW(dup, path, (uint)path.Capacity, 0);
                                if (length == 0) continue;
                                if (length >= path.Capacity)
                                {
                                    path = new StringBuilder((int)length + 1);
                                    if (GetFinalPathNameByHandleW(dup, path, (uint)path.Capacity, 0) == 0) continue;
                                }
                                string file = path.ToString();
                                if (file.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) file = @"\\" + file.Substring(8);
                                else if (file.StartsWith(@"\\?\", StringComparison.Ordinal)) file = file.Substring(4);
                                if (File.Exists(file) && AudioExtensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
                                    files.Add(file);
                            }
                            finally { CloseHandle(dup); }
                        }
                    }
                    finally { CloseHandle(process); }
                }
                finally { Marshal.FreeHGlobal(buffer); buffer = IntPtr.Zero; }
                return;
            }
        }
    }
}
