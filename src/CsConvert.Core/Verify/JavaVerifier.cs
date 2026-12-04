using System;
using System.Diagnostics;
using System.Text;

namespace CsConvert.Verify
{
    public class VerifyResult
    {
        public bool Ran { get; set; }
        public bool Success { get; set; }
        public int ExitCode { get; set; }
        public string Output { get; set; }
        /// <summary>完整输出（不截尾），给编译自愈解析错误行用。</summary>
        public string FullOutput { get; set; }
        public string Command { get; set; }
    }

    /// <summary>
    /// 编译校验：mvn compile（存在 pom.xml 时）。
    /// 没有 mvn / JDK 时给出人话提示，不假装成功。
    /// </summary>
    public class JavaVerifier
    {
        public VerifyResult Verify(string outDir, int timeoutSeconds = 300)
        {
            var result = new VerifyResult();
            if (!System.IO.File.Exists(System.IO.Path.Combine(outDir, "pom.xml")))
            {
                result.Output = "输出目录里没有 pom.xml，跳过编译校验";
                return result;
            }

            if (!ToolExists("mvn"))
            {
                result.Output = "未找到 mvn，跳过编译。安装 Maven 后可再执行 csconvert verify";
                return result;
            }

            result.Ran = true;
            result.Command = "mvn -q -DskipTests compile";

            var psi = new ProcessStartInfo
            {
                FileName = "cmd.exe",
                Arguments = "/c mvn -B -q -DskipTests compile",
                WorkingDirectory = outDir,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8
            };
            // 让 javac/maven 用英文输出，避免控制台 GBK 与 UTF-8 混排成乱码
            psi.EnvironmentVariables["JAVA_TOOL_OPTIONS"] = "-Duser.language=en -Duser.country=US";

            var sb = new StringBuilder();
            using (var proc = new Process { StartInfo = psi })
            {
                proc.OutputDataReceived += (s, e) => { if (e.Data != null) sb.AppendLine(e.Data); };
                proc.ErrorDataReceived += (s, e) => { if (e.Data != null) sb.AppendLine(e.Data); };
                proc.Start();
                proc.BeginOutputReadLine();
                proc.BeginErrorReadLine();

                if (!proc.WaitForExit(timeoutSeconds * 1000))
                {
                    try { proc.Kill(); } catch { }
                    result.ExitCode = -1;
                    result.Success = false;
                    result.FullOutput = sb.ToString();
                    result.Output = "编译超过 " + timeoutSeconds + " 秒未结束（多半在下载依赖），输出片段：\n" + Tail(sb.ToString());
                    return result;
                }

                result.ExitCode = proc.ExitCode;
                result.Success = proc.ExitCode == 0;
            }

            result.FullOutput = sb.ToString();
            result.Output = Tail(result.FullOutput);
            return result;
        }

        private static string Tail(string text)
        {
            if (string.IsNullOrEmpty(text)) return "(无输出)";
            string[] lines = text.Replace("\r", string.Empty).Split('\n');
            int start = Math.Max(0, lines.Length - 40);
            return string.Join(Environment.NewLine, lines, start, lines.Length - start);
        }

        private static bool ToolExists(string tool)
        {
            try
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = "/c where " + tool,
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using (var p = Process.Start(psi))
                {
                    p.WaitForExit(5000);
                    return p.ExitCode == 0;
                }
            }
            catch { return false; }
        }
    }
}