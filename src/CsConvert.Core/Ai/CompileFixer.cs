using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using CsConvert.Verify;

namespace CsConvert.Ai
{
    public class FixReport
    {
        public int Rounds { get; set; }
        public int FilesFixed { get; set; }
        public bool Compiled { get; set; }
        public List<string> Details { get; set; } = new List<string>();
    }

    /// <summary>
    /// 编译自愈：mvn compile 报错 → 把报错行和整个文件丢回模型 → 覆盖写 → 再编译。
    /// 这是把"人工照着报错改"变成自动的最后一步；修不动就停下来，不无限循环。
    /// </summary>
    public class CompileFixer
    {
        public Action<string> Log { get; set; } = Console.WriteLine;

        private static readonly Regex ErrorLine = new Regex(
            @"\[ERROR\]\s+(?<file>/?[A-Za-z]:[^:\r\n]*?\.java):\[(?<line>\d+)(?:,(?<col>\d+))?\]\s*(?<msg>.+)",
            RegexOptions.Compiled);

        /// <summary>一轮改动的文件上限，避免一次把几十个文件全喂给模型。</summary>
        public int MaxFilesPerRound { get; set; } = 4;

        /// <summary>单个文件送模型的字符上限，超了截断（够定位问题即可）。</summary>
        public int MaxCharsPerFile { get; set; } = 7000;

        public async Task<FixReport> RunAsync(string outDir, AiSettings settings, int rounds, CancellationToken ct)
        {
            var report = new FixReport();
            var verifier = new JavaVerifier();

            using (var client = new AiClient(settings))
            {
                for (int round = 1; round <= rounds; round++)
                {
                    ct.ThrowIfCancellationRequested();
                    VerifyResult vr = verifier.Verify(outDir, 300);
                    if (!vr.Ran)
                    {
                        report.Details.Add("无法编译校验：" + vr.Output);
                        break;
                    }

                    if (vr.Success)
                    {
                        report.Compiled = true;
                        report.Details.Add("第 " + round + " 次编译通过");
                        break;
                    }

                    var errors = ParseErrors(vr.FullOutput ?? vr.Output);
                    if (errors.Count == 0)
                    {
                        report.Details.Add("编译失败但没解析出定位信息，停止自愈");
                        break;
                    }

                    report.Rounds = round;
                    Log("  第 " + round + " 轮自愈：发现 " + errors.Count + " 条错误，涉及 "
                        + errors.Select(e => e.File).Distinct().Count() + " 个文件");

                    var byFile = errors.GroupBy(e => ResolveFile(e.File, outDir) ?? e.File, StringComparer.OrdinalIgnoreCase)
                                       .Take(MaxFilesPerRound)
                                       .ToList();

                    bool anyWritten = false;
                    foreach (var group in byFile)
                    {
                        ct.ThrowIfCancellationRequested();
                        if (!File.Exists(group.Key)) continue;

                        string current = File.ReadAllText(group.Key);
                        string snippet = Trim(current, MaxCharsPerFile);
                        string errText = string.Join("\n", group.Take(12).Select(e => "line " + e.Line + ": " + e.Message));

                        string fixedCode;
                        try
                        {
                            fixedCode = await client.ChatAsync(
                                PromptTemplates.BuildRepair(Path.GetFileName(group.Key), errText, snippet), ct)
                                .ConfigureAwait(false);
                        }
                        catch (Exception ex)
                        {
                            report.Details.Add("修复 " + Path.GetFileName(group.Key) + " 失败：" + ex.Message);
                            continue;
                        }

                        fixedCode = StripFence(fixedCode);
                        if (string.IsNullOrWhiteSpace(fixedCode) || !fixedCode.Contains("class "))
                        {
                            report.Details.Add("修复 " + Path.GetFileName(group.Key) + " 返回内容不像完整 Java 文件，跳过");
                            continue;
                        }

                        File.WriteAllText(group.Key, fixedCode, new UTF8Encoding(false));
                        anyWritten = true;
                        report.FilesFixed++;
                        report.Details.Add("重写 " + Path.GetFileName(group.Key) + "（" + group.Count() + " 条错误）");
                        Log("  已重写 " + Path.GetFileName(group.Key));
                    }

                    if (!anyWritten)
                    {
                        report.Details.Add("本轮没有任何文件被修改，停止自愈");
                        break;
                    }
                }
            }

            // 最后再确认一次真实状态，不靠猜
            VerifyResult final = new JavaVerifier().Verify(outDir, 300);
            if (final.Ran) report.Compiled = final.Success;
            if (!final.Success && final.Ran)
                File.WriteAllText(Path.Combine(outDir, "reports", "compile_errors.txt"), final.Output, new UTF8Encoding(false));

            return report;
        }

        private class JavaError
        {
            public string File { get; set; }
            public int Line { get; set; }
            public string Message { get; set; }
        }

        private static List<JavaError> ParseErrors(string output)
        {
            var list = new List<JavaError>();
            foreach (string line in output.Replace("\r", string.Empty).Split('\n'))
            {
                Match m = ErrorLine.Match(line);
                if (!m.Success) continue;

                // Maven 在 Windows 上会把绝对路径打成 /D:/xxx/BillingService.java
                string path = m.Groups["file"].Value.Trim();
                if (path.StartsWith("/", StringComparison.Ordinal)) path = path.Substring(1);
                path = path.Replace('/', '\\');

                list.Add(new JavaError
                {
                    File = path,
                    Line = int.TryParse(m.Groups["line"].Value, out int n) ? n : 0,
                    Message = m.Groups["msg"].Value.Trim()
                });
            }
            return list;
        }

        /// <summary>报错里的路径对不上时，按文件名在输出目录里找一遍（大小写/分隔符差异常见）。</summary>
        private static string ResolveFile(string path, string outDir)
        {
            if (File.Exists(path)) return path;
            try
            {
                string name = Path.GetFileName(path);
                string hit = Directory.EnumerateFiles(outDir, name, SearchOption.AllDirectories).FirstOrDefault();
                if (hit != null) return hit;
            }
            catch { }
            return null;
        }

        private static string Trim(string text, int max)
        {
            if (text.Length <= max) return text;
            return text.Substring(0, max) + "\n// ...（文件过长已截断）";
        }

        private static string StripFence(string raw)
        {
            if (raw == null) return null;
            string s = raw.Trim();
            if (!s.StartsWith("```", StringComparison.Ordinal)) return s;

            int firstLineEnd = s.IndexOf('\n');
            if (firstLineEnd > 0) s = s.Substring(firstLineEnd + 1);
            int fence = s.LastIndexOf("```", StringComparison.Ordinal);
            if (fence >= 0) s = s.Substring(0, fence);
            return s.Trim();
        }
    }
}